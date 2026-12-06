
import asyncio
import sys
from pathlib import Path
from rendezvous import Rendezvous

async def run():
    relay = await Rendezvous(wait=8, idle=10, lifetime=30).start_local()
    async with relay:
        proc = await asyncio.create_subprocess_exec(
            str(Path(sys.argv[1]).resolve()), str(relay.sockets[0].getsockname()[1])
        )
        try:
            return await asyncio.wait_for(proc.wait(), 40)
        finally:
            if proc.returncode is None:
                proc.kill()
                await proc.wait()

if __name__ == "__main__":
    raise SystemExit(asyncio.run(run()))
