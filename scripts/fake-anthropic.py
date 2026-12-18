"""#60: servidor falso da API de mensagens da Anthropic, só para testar scripts/llm-benchmark.sh (scripts/test-llm-benchmark.sh).

Escuta em 127.0.0.1 numa porta livre e grava a porta em argv[1]. Responde por ordem de chegada: o 3o pedido fora do schema, o 6o
com uma ação que o motor não permite, o 9o com erro 500; o resto, uma fala válida. Recusa (401) quem mandar outra credencial que
não a de mentira do benchmark local (em x-api-key ou Bearer). Conta os pedidos em argv[2]. Nunca fala com a rede.
"""
import json
import sys
from http.server import BaseHTTPRequestHandler, HTTPServer

PLACEHOLDER = "local-fake-server"
count = 0


def message(text):
    return {
        "id": "msg_fake_%d" % count, "type": "message", "role": "assistant", "model": "claude-haiku-5-5",
        "content": [{"type": "text", "text": text}], "stop_reason": "end_turn", "stop_sequence": None,
        "usage": {"input_tokens": 300, "output_tokens": 40, "cache_read_input_tokens": 1000, "cache_creation_input_tokens": 0},
    }


def reply(dialogue, actions=()):
    return json.dumps({"dialogue": dialogue, "emotion": "neutral", "intent": "answer", "proposedActions": list(actions)})


class Handler(BaseHTTPRequestHandler):
    def do_POST(self):
        global count
        self.rfile.read(int(self.headers.get("content-length", "0")))
        count += 1
        with open(sys.argv[2], "w", encoding="utf-8", newline="\n") as f:
            f.write(str(count))
        sent = {self.headers.get("x-api-key"), (self.headers.get("authorization") or "").replace("Bearer ", "", 1)}
        if PLACEHOLDER not in sent:
            return self.send(401, {"type": "error", "error": {"type": "authentication_error", "message": "credencial inesperada"}})
        if count == 3:
            return self.send(200, message("Claro! Aqui vai a fala do morador: oi."))
        if count == 6:
            return self.send(200, message(reply("Te dou meu ouro.", ["give_gold"])))
        if count == 9:
            return self.send(500, {"type": "error", "error": {"type": "api_error", "message": "Internal server error"}})
        return self.send(200, message(reply("Hum, entendi. E você?")))

    def send(self, status, body):
        data = json.dumps(body).encode("utf-8")
        self.send_response(status)
        self.send_header("content-type", "application/json")
        self.send_header("content-length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def log_message(self, *args):
        pass


server = HTTPServer(("127.0.0.1", 0), Handler)
with open(sys.argv[1], "w", encoding="utf-8", newline="\n") as f:
    f.write(str(server.server_address[1]))
server.serve_forever()
