"""Local-only rendezvous experiment for attended Link sessions.

Only two streams with the same random ticket may meet. No destination addresses
or executable commands are accepted. Production must authenticate the relay
transport and independently authenticate and encrypt the peer session end to end.
This module is not a public service or part of the Link release.
"""
import asyncio
import contextlib
import hmac
from dataclasses import dataclass

HOST, GUEST, READY, FAILED = b"H", b"G", b"Y", b"N"

@dataclass
class Waiting:
    peer: asyncio.Future
    finished: asyncio.Future

class Rendezvous:
    def __init__(self, *, capacity=16, wait=8, idle=15, lifetime=60, max_bytes=8 << 20):
        self.capacity = capacity
        self.wait = wait
        self.idle = idle
        self.lifetime = lifetime
        self.max_bytes = max_bytes
        self.slots = {}
        self.used = {}
        self.clients = 0
        self.pace = None

    async def accept(self, reader, writer):
        self.clients += 1
        own = key = None
        try:
            if self.clients > self.capacity * 2:
                return
            role = await asyncio.wait_for(reader.readexactly(1), 2)
            key = await asyncio.wait_for(reader.readexactly(32), 2)
            if role not in (HOST, GUEST) or hmac.compare_digest(key, bytes(32)):
                return
            loop = asyncio.get_running_loop()
            now = loop.time()
            self.used = {k: v for k, v in self.used.items() if v > now}
            if role == HOST:
                if key in self.slots or key in self.used or len(self.slots) >= self.capacity:
                    await self.reply(writer, FAILED)
                    return
                own = Waiting(loop.create_future(), loop.create_future())
                self.slots[key] = own
                await self.reply(writer, READY)  # reservation, not consent
                other_r, other_w = await asyncio.wait_for(asyncio.shield(own.peer), self.wait)
                try:
                    await self.reply(writer, READY)  # switch to opaque bytes
                    await self.reply(other_w, READY)
                    await asyncio.wait_for(self.bridge(reader, writer, other_r, other_w), self.lifetime)
                finally:
                    if not own.finished.done():
                        own.finished.set_result(None)
            else:
                match = self.slots.get(key)
                if match is None or match.peer.done() or len(self.used) >= self.capacity * 8:
                    await self.reply(writer, FAILED)
                    return
                self.used[key] = now + self.wait
                match.peer.set_result((reader, writer))
                await asyncio.wait_for(asyncio.shield(match.finished), self.lifetime + 2)
        except (OSError, EOFError, asyncio.TimeoutError):
            pass
        finally:
            if own is not None:
                if self.slots.get(key) is own:
                    del self.slots[key]
                if not own.finished.done():
                    own.finished.set_result(None)
            self.clients -= 1
            writer.close()
            with contextlib.suppress(OSError, asyncio.TimeoutError):
                await asyncio.wait_for(writer.wait_closed(), 2)

    @staticmethod
    async def reply(writer, data):
        writer.write(data)
        await asyncio.wait_for(writer.drain(), 2)

    async def bridge(self, a, aw, b, bw):
        remaining = self.max_bytes

        async def copy(src, dst):
            nonlocal remaining
            while True:
                data = await asyncio.wait_for(src.read(32768), self.idle)
                if not data or len(data) > remaining:
                    return
                remaining -= len(data)
                if self.pace is not None:
                    await self.pace(len(data))
                dst.write(data)
                await asyncio.wait_for(dst.drain(), self.idle)

        tasks = [asyncio.create_task(copy(a, bw)), asyncio.create_task(copy(b, aw))]
        try:
            await asyncio.wait(tasks, return_when=asyncio.FIRST_COMPLETED)
        finally:
            for task in tasks:
                task.cancel()
            await asyncio.gather(*tasks, return_exceptions=True)

    async def start_local(self):
        return await asyncio.start_server(self.accept, "127.0.0.1", 0, limit=65536, backlog=16)
