import asyncio
import secrets
import unittest

from rendezvous import Rendezvous

class RelayTests(unittest.IsolatedAsyncioTestCase):
    async def asyncSetUp(self):
        self.relay = Rendezvous(wait=.22, idle=1, lifetime=2, max_bytes=512)
        self.server = await self.relay.start_local()
        self.addr = self.server.sockets[0].getsockname()
        self.peers = []

    async def asyncTearDown(self):
        for _, w in self.peers:
            w.close()
        await asyncio.gather(*(w.wait_closed() for _, w in self.peers), return_exceptions=True)
        self.server.close()
        await self.server.wait_closed()

    async def connect(self, role, ticket):
        r, w = await asyncio.open_connection(*self.addr)
        self.peers.append((r, w))
        w.write(role + ticket)
        await w.drain()
        return r, w

    async def read(self, r, count):
        return await asyncio.wait_for(r.read(count), 1.5)

    async def test_bidirectional_and_one_use(self):
        token = secrets.token_bytes(32)
        h, hw = await self.connect(b"H", token)
        self.assertEqual(await self.read(h, 1), b"Y")
        g, gw = await self.connect(b"G", token)
        self.assertEqual(await self.read(g, 1), b"Y")
        self.assertEqual(await self.read(h, 1), b"Y")
        x, _ = await self.connect(b"G", token)
        self.assertEqual(await self.read(x, 1), b"N")
        hw.write(b"synthetic-image")
        gw.write(b"synthetic-ack")
        self.assertEqual(await self.read(g, 32), b"synthetic-image")
        self.assertEqual(await self.read(h, 32), b"synthetic-ack")
        gw.close()
        self.assertEqual(await self.read(h, 1), b"")
        x, _ = await self.connect(b"H", token)
        self.assertEqual(await self.read(x, 1), b"N")

    async def test_wrong_ticket_duplicate_host_and_expired(self):
        token = secrets.token_bytes(32)
        h, _ = await self.connect(b"H", token)
        self.assertEqual(await self.read(h, 1), b"Y")
        a, _ = await self.connect(b"G", secrets.token_bytes(32))
        self.assertEqual(await self.read(a, 1), b"N")
        a, _ = await self.connect(b"H", token)
        self.assertEqual(await self.read(a, 1), b"N")
        self.assertEqual(await self.read(h, 1), b"")
        a, _ = await self.connect(b"G", token)
        self.assertEqual(await self.read(a, 1), b"N")

    async def test_session_byte_limit(self):
        token = secrets.token_bytes(32)
        h, hw = await self.connect(b"H", token)
        self.assertEqual(await self.read(h, 1), b"Y")
        g, gw = await self.connect(b"G", token)
        self.assertEqual(await self.read(g, 1), b"Y")
        self.assertEqual(await self.read(h, 1), b"Y")
        hw.write(bytes(512))
        await asyncio.wait_for(g.readexactly(512), 1)
        gw.write(b"x")
        self.assertEqual(await self.read(h, 1), b"")

if __name__ == "__main__":
    unittest.main(verbosity=2)
