"""Windows Link TLS 1.2 framing fixture; loopback, synthetic image only."""
import base64
import hashlib
import pathlib
import secrets
import socket
import ssl
import struct
import subprocess
import sys
import tempfile
import threading
import time

def run_fixture(exe, ctx, cert_digest, jpeg, scenario):
    server = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    server.bind(("127.0.0.1", 0))
    server.listen(1)
    server.settimeout(8)
    port = server.getsockname()[1]
    secret = secrets.token_bytes(24)
    digest = bytes(32) if scenario == "pin" else cert_digest
    data = bytes([127, 0, 0, 1]) + struct.pack(">H", port) + digest + secret
    code = "linc1." + base64.urlsafe_b64encode(data).decode().rstrip("=")
    errors = []

    def fixture():
        try:
            with server, server.accept()[0] as raw:
                raw.settimeout(8)
                try:
                    sock = ctx.wrap_socket(raw, server_side=True)
                except (ssl.SSLError, ConnectionError):
                    if scenario == "pin":
                        return
                    raise
                with sock, sock.makefile("rb") as stream:
                    hello = stream.read(5)
                    if scenario == "pin":
                        assert not hello, "client sent bytes despite pin mismatch"
                        return
                    assert hello == packet(1, secret)[:5]
                    assert stream.read(len(secret)) == secret
                    if scenario == "before-consent":
                        sock.sendall(packet(3, jpeg))
                        return
                    verdict = {"denied": b"\x00", "control": b"\x02"}.get(scenario, b"\x01")
                    sock.sendall(packet(2, verdict))
                    if scenario == "too-big":
                        sock.sendall(struct.pack(">BI", 3, 750001))
                    elif scenario == "frame":
                        assert stream.read(5) == packet(4, b""), "missing receiver heartbeat"
                        frame = packet(3, jpeg)
                        sock.sendall(frame[:2])
                        time.sleep(0.1)
                        sock.sendall(frame[2:])
                        # A real host keeps the session open after delivering a frame.
                        while stream.read(5):
                            pass
        except Exception as exc:
            errors.append(exc)

    worker = threading.Thread(target=fixture, daemon=True)
    worker.start()
    result = subprocess.run([exe, code, scenario], timeout=20)
    worker.join(timeout=9)
    assert not worker.is_alive() and not errors and result.returncode == 0, (scenario, result.returncode, errors)
    print("PASS", scenario, flush=True)

def packet(tag, data):
    return struct.pack(">BI", tag, len(data)) + data

def main():
    with tempfile.TemporaryDirectory() as folder:
        folder = pathlib.Path(folder)
        key, cert = folder / "key.pem", folder / "cert.pem"
        subprocess.run(["openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-days", "1",
                        "-subj", "/CN=Link session", "-keyout", str(key), "-out", str(cert)],
                       check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
        ctx.minimum_version = ctx.maximum_version = ssl.TLSVersion.TLSv1_2
        ctx.load_cert_chain(cert, key)
        digest = hashlib.sha256(ssl.PEM_cert_to_DER_cert(cert.read_text())).digest()
        ppm = folder / "frame.bmp"
        pixels = bytes([180, 110, 30]) * 256
        ppm.write_bytes(struct.pack("<2sIHHI", b"BM", 54 + len(pixels), 0, 0, 54)
                        + struct.pack("<IiiHHIIiiII", 40, 16, 16, 1, 24, 0, len(pixels), 0, 0, 0, 0)
                        + pixels)
        photo = folder / "frame.jpg"
        subprocess.run(["sips", "-s", "format", "jpeg", str(ppm), "--out", str(photo)],
                       check=True, stdout=subprocess.DEVNULL)
        for scenario in ("frame", "denied", "control", "pin", "too-big", "before-consent"):
            run_fixture(sys.argv[1], ctx, digest, photo.read_bytes(), scenario)

if __name__ == "__main__":
    main()