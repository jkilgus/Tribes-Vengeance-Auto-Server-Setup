#!/usr/bin/env python3
"""Hands out the .uz2 files in the files folder over HTTP, so Tribes: Vengeance players get mods and maps
faster than through the game. It only reads, and only from that folder. Restart it after a change here:
    systemctl --user restart tribes-downloads"""
import os, re, socket, sys, threading, time
from urllib.parse import unquote_to_bytes

PORT = 7780
SPEED_MBIT = 5          # for all downloads together, in Mbit/s, so that they can't make the game lag
FOLDER = os.path.join(os.path.dirname(os.path.realpath(__file__)), "files")

MAX_REQUEST, READ_SECONDS, WRITE_SECONDS, MAX_CONNECTIONS, CHUNK = 8192, 10, 30, 32, 16384
GOOD = re.compile(r"[A-Za-z0-9_.-]+\.(u|tvm|pkg)\.uz2")
slots = threading.BoundedSemaphore(MAX_CONNECTIONS)
pace_lock, pace_next = threading.Lock(), 0.0


def pace(size):
    """Waits for this piece's turn. All connections share one queue, so the cap is for the total."""
    global pace_next
    with pace_lock:
        now = time.monotonic()
        start = max(now, pace_next)
        pace_next = start + size * 8 / (SPEED_MBIT * 1e6)
    time.sleep(max(0.0, start - now))


def read_request(c):
    """The whole request must arrive within 10 seconds and 8 KB. Anything else counts as a bad request."""
    data, end = b"", time.monotonic() + READ_SECONDS
    while len(data) < MAX_REQUEST:
        left = end - time.monotonic()
        if left <= 0:
            return None
        c.settimeout(left)
        part = c.recv(MAX_REQUEST - len(data))
        if not part:
            return None
        data += part
        if b"\r\n\r\n" in data:
            return data
    return None


def find(request):
    """Returns (method, open file), or None. The asked name is only compared with the names in the folder."""
    if request is None:
        return None
    parts = request.split(b"\r\n", 1)[0].split(b" ")
    if len(parts) != 3 or parts[0] not in (b"GET", b"HEAD") or not parts[2].startswith(b"HTTP/1.") or not parts[1].startswith(b"/"):
        return None
    # The game writes even dots and underscores as %2e and %5f, so the name is decoded once and then checked.
    name = unquote_to_bytes(parts[1][1:]).decode("latin-1")
    if not GOOD.fullmatch(name):
        return None
    with os.scandir(FOLDER) as entries:
        for e in entries:
            if e.name.lower() == name.lower() and e.is_file(follow_symlinks=False):
                return parts[0], os.fdopen(os.open(e.path, os.O_RDONLY | os.O_NOFOLLOW), "rb")
    return None


def head(status, length):
    return (f"HTTP/1.0 {status}\r\nContent-Type: application/octet-stream\r\n"
            f"Content-Length: {length}\r\nConnection: close\r\n\r\n").encode("ascii")


def serve(c):
    try:
        with c:
            found = find(read_request(c))
            c.settimeout(WRITE_SECONDS)
            if not found:
                c.sendall(head("404 Not Found", 0))
            else:
                method, f = found
                with f:
                    left = os.fstat(f.fileno()).st_size
                    c.sendall(head("200 OK", left))
                    while method == b"GET" and left:
                        data = f.read(min(CHUNK, left))
                        if not data:
                            break
                        pace(len(data))
                        c.sendall(data)
                        left -= len(data)
            c.shutdown(socket.SHUT_WR)
    except OSError:
        pass            # the player left, or was too slow
    finally:
        slots.release()


def main():
    listener = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    listener.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    listener.bind((sys.argv[1] if len(sys.argv) > 1 else "0.0.0.0", PORT))
    listener.listen(64)
    print(f"Handing out {FOLDER} on TCP {PORT}, at most {SPEED_MBIT} Mbit/s in total", flush=True)
    while True:
        try:
            c, _ = listener.accept()
        except OSError:
            time.sleep(0.05)
            continue
        if not slots.acquire(blocking=False):
            c.close()
            continue
        try:
            threading.Thread(target=serve, args=(c,), daemon=True).start()
        except RuntimeError:
            slots.release()
            c.close()


if __name__ == "__main__":
    sys.exit(main())
