#!/usr/bin/env python3
"""A BitTorrent tracker on this computer that does what it is told, to see how the program takes it:

    python3 tools/tracker.py <port> <log> <orders>

It adds every request to the log, one JSON object a line, and reads the orders, a JSON file, again before each answer:

    {"interval": 60, "complete": 5, "incomplete": 7}

What else the orders can say:

    delay     wait this many seconds before the answer
    warning   add this warning to the answer
    failure   refuse the torrent with this reason
    html      true: answer with a web page, as a server without its tracker does
    silent    true: keep the connection open and never answer
    drop      true: close the connection without an answer
    only      all this only for one event, for example "stopped"; "update" is an announce without an event
"""

import http.server
import json
import sys
import threading
import time
from collections import Counter
from pathlib import Path

from torrents import bencode

PEERS = bytes([10, 0, 0, 1, 0x1A, 0xE1, 10, 0, 0, 2, 0x1A, 0xE1])
SILENCE_SECONDS = 600


class Tracker(http.server.ThreadingHTTPServer):
    """Listens at once, on a free port when none is given. `requests` has what it was asked, the oldest first."""

    # A thousand torrents that are started together all connect at the same moment.
    request_queue_size = 2000

    def __init__(self, port=0, **orders):
        super().__init__(("127.0.0.1", port), Answer)
        self.address = f"http://127.0.0.1:{self.server_port}"
        self.url = self.address + "/announce"
        self.orders = orders
        self.requests = []

        # What it was asked to fetch from elsewhere, when it is used as a proxy. It fetches nothing.
        self.elsewhere = []
        threading.Thread(target=self.serve_forever, daemon=True).start()

    def remember(self, request):
        self.requests.append(request)

    def read_orders(self):
        return self.orders

    def events(self):
        """How many announces there were with each event."""
        return dict(Counter(request["event"] for request in self.requests if request["path"] == "/announce"))

    def handle_error(self, request, client_address):
        """A program that ends does not wait for its answer."""
        if not isinstance(sys.exc_info()[1], ConnectionError):
            super().handle_error(request, client_address)


class LoggingTracker(Tracker):
    """The one of the command line."""

    def __init__(self, port, log, orders):
        self.orders_file = Path(orders)
        self.log = open(log, "a", encoding="utf-8", buffering=1)
        self.lock = threading.Lock()
        super().__init__(port)

    def remember(self, request):
        with self.lock:
            self.log.write(json.dumps(request) + "\n")

    def read_orders(self):
        try:
            return json.loads(self.orders_file.read_text(encoding="utf-8"))
        except (OSError, ValueError):
            # Not there, or just being written.
            return {}


class Answer(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        path, _, query = self.path.partition("?")
        if not path.startswith("/"):
            self.refuse(path)
            return

        values = dict(part.partition("=")[::2] for part in query.split("&"))
        event = values.get("event") or "update"
        self.server.remember({"time": time.time(), "path": path, "event": event, "query": values, "headers": dict(self.headers)})

        orders = self.server.read_orders()
        usual = {key: orders[key] for key in ("interval", "complete", "incomplete") if key in orders}
        if orders.get("only", event) != event:
            orders = usual
        time.sleep(orders.get("delay", 0))
        if orders.get("silent"):
            time.sleep(SILENCE_SECONDS)
        elif orders.get("drop"):
            self.close_connection = True
        elif orders.get("html"):
            self.send(502, "text/html", b"<html><head><title>502 Bad Gateway</title></head><body>Oops</body></html>")
        elif path != "/announce":
            self.send(200, "text/plain", bencode({"files": {}}))
        elif orders.get("failure"):
            self.send(200, "text/plain", bencode({"failure reason": orders["failure"]}))
        else:
            answer = {"interval": 1800, "complete": 5, "incomplete": 7, "peers": PEERS, **usual}
            if orders.get("warning"):
                answer["warning message"] = orders["warning"]
            self.send(200, "text/plain", bencode(answer))

    def do_CONNECT(self):
        self.refuse(self.path)

    def refuse(self, address):
        self.server.elsewhere.append(address)
        self.send(403, "text/plain", b"This tracker fetches nothing.")

    def send(self, status, kind, body):
        self.send_response(status)
        self.send_header("Content-Type", kind)
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def log_message(self, *args):
        pass


def main():
    if len(sys.argv) != 4:
        sys.exit(__doc__)
    tracker = LoggingTracker(int(sys.argv[1]), sys.argv[2], sys.argv[3])
    print(f"listening at {tracker.url}", flush=True)
    try:
        threading.Event().wait()
    except KeyboardInterrupt:
        pass


if __name__ == "__main__":
    main()
