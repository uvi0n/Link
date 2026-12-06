"""Closed pilot front door. It only forwards paired Link TLS streams."""
import asyncio
import hmac
import os
import ssl
import sys
from pathlib import Path
from rendezvous import Rendezvous

async def main():
    directory = Path(os.environ["CREDENTIALS_DIRECTORY"])
    token = (directory / "admission").read_bytes()
    if len(token) != 32:
        raise ValueError("Invalid closed-test configuration")
    outer = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    outer.minimum_version = ssl.TLSVersion.TLSv1_2
    outer.load_cert_chain(directory / "certificate", directory / "private-key")
    relay = Rendezvous(capacity=6, wait=295, idle=65, lifetime=3600, max_bytes=8 << 30)
    pending = 0

    async def accept(r, w):
        nonlocal pending
        pending += 1
        try:
            if pending <= 20 and hmac.compare_digest(token, await asyncio.wait_for(r.readexactly(32), 3)):
                await relay.accept(r, w)
        except (OSError, EOFError, asyncio.TimeoutError):
            pass
        finally:
            pending -= 1
            w.close()
            try:
                await asyncio.wait_for(w.wait_closed(), 2)
            except (OSError, asyncio.TimeoutError):
                pass

    port = int(sys.argv[1])
    async with await asyncio.start_server(accept, "0.0.0.0", port, ssl=outer,
                                           ssl_handshake_timeout=5, limit=65536, backlog=16) as server:
        await server.serve_forever()

if __name__ == "__main__":
    asyncio.run(main())
