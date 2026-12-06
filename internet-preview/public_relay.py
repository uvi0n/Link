"""Link rendezvous: bounded, opaque, paired outbound streams only."""
import asyncio
import ssl
import os
import sys
from pathlib import Path
from rendezvous import Rendezvous

async def main():
    directory = Path(os.environ["CREDENTIALS_DIRECTORY"])
    outer = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    outer.minimum_version = ssl.TLSVersion.TLSv1_2
    outer.load_cert_chain(directory / "certificate", directory / "private-key")
    relay = Rendezvous(capacity=8, wait=295, idle=70, lifetime=3600, max_bytes=8 << 30)
    pending = 0
    by_address = {}
    next_write = 0.0

    async def pace(count):
        nonlocal next_write
        now = asyncio.get_running_loop().time()
        # Shared ceiling of 45 Mbps for media forwarded by this service.
        start = max(now, next_write)
        next_write = start + count / 5625000
        if start > now:
            await asyncio.sleep(start - now)

    relay.pace = pace

    async def accept(r, w):
        nonlocal pending
        addr = w.get_extra_info("peername")
        ip = addr[0] if addr else ""
        if not ip or pending >= 20 or by_address.get(ip, 0) >= 8:
            w.close()
            return
        pending += 1
        by_address[ip] = by_address.get(ip, 0) + 1
        try:
            # Protocol marker, not a shared password embedded in the binary.
            marker = await asyncio.wait_for(r.readexactly(32), 3)
            if marker == bytes(32):
                await relay.accept(r, w)
        except (OSError, EOFError, asyncio.TimeoutError):
            pass
        finally:
            pending -= 1
            by_address[ip] -= 1
            if not by_address[ip]:
                del by_address[ip]
            w.close()
            try:
                await asyncio.wait_for(w.wait_closed(), 2)
            except (OSError, asyncio.TimeoutError):
                pass

    async with await asyncio.start_server(accept, "0.0.0.0", int(sys.argv[1]), ssl=outer,
                                           ssl_handshake_timeout=5, limit=65536, backlog=16) as server:
        await server.serve_forever()

if __name__ == "__main__":
    asyncio.run(main())
