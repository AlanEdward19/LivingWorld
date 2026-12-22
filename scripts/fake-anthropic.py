"""#60: servidor falso da API de mensagens da Anthropic, só para testar scripts/llm-benchmark.sh (scripts/test-llm-benchmark.sh).

Escuta em 127.0.0.1 numa porta livre e grava a porta em argv[1]. Responde por ordem de chegada: o 3o pedido fora do schema, o 6o
com uma ação que o motor não permite, o 9o com erro 500; o resto, uma fala válida. Recusa (401) quem mandar outra credencial que
não a de mentira do benchmark local (em x-api-key ou Bearer). Conta os pedidos em argv[2]. Nunca fala com a rede.
"""
import json
import sys
import threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

PLACEHOLDER = "local-fake-server"
count = 0
gate = threading.Lock()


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
        with gate:  # #663: o número do pedido e o arquivo de contagem andam juntos, mesmo com conexões em paralelo
            count += 1
            n = count
            with open(sys.argv[2], "w", encoding="utf-8", newline="\n") as f:
                f.write(str(n))
        sent = {self.headers.get("x-api-key"), (self.headers.get("authorization") or "").replace("Bearer ", "", 1)}
        if PLACEHOLDER not in sent:
            return self.send(401, {"type": "error", "error": {"type": "authentication_error", "message": "credencial inesperada"}})
        if n == 3:
            return self.send(200, message("Claro! Aqui vai a fala do morador: oi."))
        if n == 6:
            return self.send(200, message(reply("Te dou meu ouro.", ["give_gold"])))
        if n == 9:
            return self.send(500, {"type": "error", "error": {"type": "api_error", "message": "Internal server error"}})
        return self.send(200, message(reply("Hum, entendi. E você?")))

    def send(self, status, body):
        data = json.dumps(body).encode("utf-8")
        self.send_response(status)
        self.send_header("content-type", "application/json")
        self.send_header("content-length", str(len(data)))
        self.send_header("connection", "close")  # #663: nunca reaproveitar conexão: cada pedido é uma conexão nova
        self.end_headers()
        self.wfile.write(data)

    def log_message(self, *args):
        pass


# #663: um servidor de uma thread só atende uma conexão por vez: uma conexão ociosa ou meio aberta (o cliente .NET abre conexões
# de reserva e as fecha por conta própria) travava o accept e os pedidos seguintes caíam como "offline" no CI sob carga. Uma
# thread por conexão, fila de escuta grande e threads daemon (o servidor morre junto com o teste) tiram essa dependência de tempo.
ThreadingHTTPServer.request_queue_size = 128
ThreadingHTTPServer.daemon_threads = True
server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
with open(sys.argv[1], "w", encoding="utf-8", newline="\n") as f:
    f.write(str(server.server_address[1]))
server.serve_forever()
