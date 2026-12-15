"""
Bridge tipis: Claude Desktop (stdio, JSON per baris) <-> named pipe lokal ke add-in ArcGIS Pro.

Tanpa dependensi (hanya pustaka standar). Tetap hidup walau ArcGIS Pro belum "Start":
saat Pro belum siap, bridge menjawab sendiri; begitu server di Pro dijalankan, bridge tersambung
otomatis, mengulang handshake, dan memberi tahu Claude bahwa daftar tools berubah.
"""
import asyncio
import json
import sys
import threading

PIPE = r"\\.\pipe\ArcGisProMcp"
LIST_CHANGED = '{"jsonrpc":"2.0","method":"notifications/tools/list_changed"}'

_out_lock = threading.Lock()


def write_out(line: str) -> None:
    data = (line + "\n").encode("utf-8")
    with _out_lock:
        sys.stdout.buffer.write(data)
        sys.stdout.buffer.flush()


def reply(msg_id, result) -> None:
    write_out(json.dumps({"jsonrpc": "2.0", "id": msg_id, "result": result}, ensure_ascii=False))


class Bridge:
    def __init__(self) -> None:
        self.reader = None
        self.writer = None
        self.connected = False
        self.init_msg = None
        self.initialized = False
        self.replay = 0
        self.lock = asyncio.Lock()

    async def try_connect(self) -> bool:
        async with self.lock:
            if self.connected:
                return True
            loop = asyncio.get_running_loop()
            try:
                reader = asyncio.StreamReader(limit=64 * 1024 * 1024)
                protocol = asyncio.StreamReaderProtocol(reader)
                transport, _ = await loop.create_pipe_connection(lambda: protocol, PIPE)
                writer = asyncio.StreamWriter(transport, protocol, reader, loop)
            except (FileNotFoundError, OSError):
                return False
            self.reader, self.writer, self.connected = reader, writer, True
            asyncio.ensure_future(self.pump(reader, writer))
            try:
                if self.init_msg is not None:
                    self.replay += 1
                    m = dict(self.init_msg)
                    m["id"] = f"bridge-init-{self.replay}"
                    self.writer.write((json.dumps(m) + "\n").encode("utf-8"))
                    if self.initialized:
                        self.writer.write(b'{"jsonrpc":"2.0","method":"notifications/initialized"}\n')
                    await self.writer.drain()
            except Exception:
                self.drop(writer)
                return False
        if self.initialized:
            write_out(LIST_CHANGED)
        return True

    def drop(self, writer) -> bool:
        if self.writer is not writer or writer is None:
            return False
        self.connected = False
        self.reader = self.writer = None
        try:
            writer.close()
        except Exception:
            pass
        return True

    async def pump(self, reader, writer) -> None:
        try:
            while True:
                line = await reader.readline()
                if not line:
                    break
                text = line.decode("utf-8", errors="replace").rstrip("\r\n")
                if not text or '"id":"bridge-init-' in text:
                    continue
                write_out(text)
        except Exception:
            pass
        if self.drop(writer) and self.initialized:
            write_out(LIST_CHANGED)

    async def forward(self, line: str) -> bool:
        if not self.connected:
            return False
        try:
            self.writer.write((line + "\n").encode("utf-8"))
            await self.writer.drain()
            return True
        except Exception:
            self.drop(self.writer)
            return False

    async def reconnect_loop(self) -> None:
        while True:
            try:
                if not self.connected:
                    await self.try_connect()
            except Exception:
                pass
            await asyncio.sleep(2)

    async def handle(self, line: str) -> None:
        try:
            msg = json.loads(line)
        except Exception:
            msg = None
        method = msg.get("method") if isinstance(msg, dict) else None
        msg_id = msg.get("id") if isinstance(msg, dict) else None

        if method == "initialize":
            self.init_msg = msg
        elif method == "notifications/initialized":
            self.initialized = True

        if await self.try_connect() and await self.forward(line):
            return

        # Pro belum Start: jawab lokal agar Claude tidak menganggap server error.
        if msg_id is None or method is None:
            return
        if method == "initialize":
            ver = (msg.get("params") or {}).get("protocolVersion", "2025-06-18")
            reply(msg_id, {
                "protocolVersion": ver,
                "capabilities": {"tools": {"listChanged": True}},
                "serverInfo": {"name": "arcgis-pro-bridge", "version": "offline"},
            })
        elif method == "ping":
            reply(msg_id, {})
        elif method == "tools/list":
            reply(msg_id, {"tools": [{
                "name": "arcgis_pro_status",
                "description": "ArcGIS Pro MCP server is not running. Call this to see how to start it.",
                "inputSchema": {"type": "object", "properties": {}},
            }]})
        elif method == "tools/call":
            reply(msg_id, {"content": [{"type": "text", "text":
                "ArcGIS Pro MCP server belum berjalan. Buka ArcGIS Pro, pilih tab 'Claude MCP', lalu klik 'Start'. "
                "Setelah tersambung, daftar tools akan diperbarui otomatis."}], "isError": True})
        elif method == "resources/list":
            reply(msg_id, {"resources": []})
        elif method == "prompts/list":
            reply(msg_id, {"prompts": []})
        else:
            write_out(json.dumps({"jsonrpc": "2.0", "id": msg_id,
                                  "error": {"code": -32601, "message": "Method not found"}}))

    async def run(self) -> None:
        loop = asyncio.get_running_loop()
        asyncio.ensure_future(self.reconnect_loop())
        while True:
            raw = await loop.run_in_executor(None, sys.stdin.buffer.readline)
            if not raw:
                break
            line = raw.decode("utf-8", errors="replace").strip()
            if line:
                asyncio.ensure_future(self.handle(line))
        # stdin tertutup: beri waktu singkat agar balasan terakhir terkirim
        await asyncio.sleep(0.2)


def main() -> None:
    if sys.platform != "win32":
        sys.stderr.write("arcgis-pro-mcp hanya berjalan di Windows (named pipe ArcGIS Pro).\n")
        sys.exit(1)
    try:
        asyncio.run(Bridge().run())
    except KeyboardInterrupt:
        pass


if __name__ == "__main__":
    main()
