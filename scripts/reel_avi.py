# -*- coding: utf-8 -*-
"""#591 (AD-400): corta e junta o AVI MJPEG do `--write-movie` do Godot sem ffmpeg (nenhuma dependência nova).

O Godot grava um AVI 1.0: `hdrl` (avih, um `strl` de vídeo MJPG com `odml/dmlh` e um de áudio PCM), `movi` com um quadro `00db`
(um JPEG inteiro) seguido do áudio dele (`01wb`) e o índice `idx1`. Todo quadro é chave: cortar é copiar os quadros [início, fim)
com o áudio de cada um e reescrever as contagens (avih, strh, dmlh) e o índice. Juntar é o mesmo com os quadros de vários arquivos
do mesmo tamanho e ritmo.

Uso:
  python3 scripts/reel_avi.py split <origem.avi> <marcas.txt> <pasta>   marcas: "<arquivo-saida> <início> <fim>" por linha
  python3 scripts/reel_avi.py join <saida.avi> <a.avi> [b.avi ...]
  python3 scripts/reel_avi.py info <arquivo.avi>                          quadros, segundos, largura x altura
  python3 scripts/reel_avi.py selftest                                   AVI sintético cortado e juntado (sem Godot, sem GPU)
"""
import os
import struct
import sys
import tempfile

KEYFRAME = 0x10
LIMIT = 0xFFFFFFFF - (64 << 20)  # o tamanho do RIFF é de 32 bits: acima disto, um arquivo por cena


def _chunks(f, start, end):
    """(id, posição do cabeçalho, tamanho, tipo da lista ou None) dos pedaços entre start e end."""
    pos = start
    while pos + 8 <= end:
        f.seek(pos)
        head = f.read(12)
        if len(head) < 8:
            return
        cid, size = head[:4], struct.unpack("<I", head[4:8])[0]
        kind = head[8:12] if cid in (b"RIFF", b"LIST") else None
        if pos + 8 + size > end:  # o RIFF do Godot pode passar do fim do arquivo: corta no que existe
            size = end - pos - 8
        yield cid, pos, size, kind
        pos += 8 + size + (size & 1)


class Avi:
    def __init__(self, path):
        self.path = path
        self.file = open(path, "rb")
        end = os.path.getsize(path)
        riff = next(_chunks(self.file, 0, end))
        if riff[0] != b"RIFF" or riff[3] != b"AVI ":
            raise ValueError("%s não é AVI" % path)
        self.hdrl = None
        self.frames = []  # cada quadro: [(id, posição dos dados, tamanho), ...] o vídeo primeiro, depois o áudio dele
        for cid, pos, size, kind in _chunks(self.file, 12, min(end, 8 + riff[2])):
            if cid == b"LIST" and kind == b"hdrl":
                self.file.seek(pos)
                self.hdrl = bytearray(self.file.read(8 + size))
            elif cid == b"LIST" and kind == b"movi":
                for sub, spos, ssize, _ in _chunks(self.file, pos + 12, pos + 8 + size):
                    if sub[2:] in (b"db", b"dc"):
                        self.frames.append([(sub, spos + 8, ssize)])
                    elif sub[2:] == b"wb":
                        if not self.frames:
                            self.frames.append([])
                        self.frames[-1].append((sub, spos + 8, ssize))
        if self.hdrl is None:
            raise ValueError("%s sem cabeçalho hdrl" % path)
        avih = self._find(b"avih")
        self.width, self.height = struct.unpack_from("<II", self.hdrl, avih + 32)
        self.usec = struct.unpack_from("<I", self.hdrl, avih)[0]

    def _find(self, cid, after=0):
        at = self.hdrl.find(cid, after)
        if at < 0:
            raise ValueError("%s sem %s" % (self.path, cid.decode()))
        return at + 8

    def read(self, pos, size):
        self.file.seek(pos)
        return self.file.read(size)

    def close(self):
        self.file.close()


def _header(hdrl, frames, audio_bytes):
    """O hdrl com as contagens novas: quadros (avih, strh do vídeo, dmlh) e amostras de áudio (strh do áudio)."""
    h = bytearray(hdrl)
    avih = h.find(b"avih") + 8
    struct.pack_into("<I", h, avih + 16, frames)
    at = 0
    while True:
        at = h.find(b"strh", at)
        if at < 0:
            break
        data = at + 8
        kind = bytes(h[data:data + 4])
        if kind == b"vids":
            struct.pack_into("<I", h, data + 32, frames)
        elif kind == b"auds":
            strf = h.find(b"strf", data) + 8
            align = max(1, struct.unpack_from("<H", h, strf + 12)[0])
            struct.pack_into("<I", h, data + 32, audio_bytes // align)
        at = data
    dmlh = h.find(b"dmlh")
    if dmlh >= 0:
        struct.pack_into("<I", h, dmlh + 8, frames)
    return bytes(h)


def write(out, pieces):
    """pieces: [(Avi, [índices dos quadros])]. Todos com o mesmo tamanho e ritmo."""
    base = pieces[0][0]
    for avi, _ in pieces:
        if (avi.width, avi.height, avi.usec) != (base.width, base.height, base.usec):
            raise ValueError("%s tem outro tamanho ou ritmo que %s" % (avi.path, base.path))
    total = sum(8 + s + (s & 1) for avi, idx in pieces for i in idx for _, _, s in avi.frames[i])
    if total > LIMIT:
        raise ValueError("%s passaria de 4 GB (limite do AVI): use os arquivos por cena" % out)
    frames = sum(len(idx) for _, idx in pieces)
    audio = sum(s for avi, idx in pieces for i in idx for cid, _, s in avi.frames[i] if cid[2:] == b"wb")
    hdrl = _header(base.hdrl, frames, audio)
    index = bytearray()
    with open(out, "wb") as f:
        f.write(b"RIFF\0\0\0\0AVI ")
        f.write(hdrl)
        movi = f.tell()
        f.write(b"LIST" + struct.pack("<I", 4 + total) + b"movi")
        for avi, idx in pieces:
            for i in idx:
                for cid, pos, size in avi.frames[i]:
                    index += cid + struct.pack("<III", KEYFRAME, f.tell() - (movi + 8), size)
                    f.write(cid + struct.pack("<I", size) + avi.read(pos, size) + (b"\0" if size & 1 else b""))
        f.write(b"idx1" + struct.pack("<I", len(index)) + index)
        end = f.tell()
        f.seek(4)
        f.write(struct.pack("<I", end - 8))
    return frames


def split(src, marks, folder):
    avi = Avi(src)
    made = []
    with open(marks, encoding="utf-8") as lines:
        for line in lines:
            parts = line.split()
            if len(parts) != 3:
                continue
            name, start, end = parts[0], max(0, int(parts[1])), min(len(avi.frames), int(parts[2]))
            if end - start < 2:
                print("reel_avi: %s sem quadros (%s..%s de %d)" % (name, parts[1], parts[2], len(avi.frames)), file=sys.stderr)
                continue
            out = os.path.join(folder, name)
            n = write(out, [(avi, range(start, end))])
            made.append(out)
            print("%s %d quadros %.1f s" % (name, n, n * avi.usec / 1e6))
    avi.close()
    return made


def join(out, sources):
    avis = [Avi(s) for s in sources]
    n = write(out, [(a, range(len(a.frames))) for a in avis])
    for a in avis:
        a.close()
    print("%s %d quadros %.1f s" % (os.path.basename(out), n, n * avis[0].usec / 1e6))


def info(path):
    avi = Avi(path)
    bad = sum(1 for fr in avi.frames if not fr or avi.read(fr[0][1], 2) != b"\xff\xd8")
    print("%d quadros %.2f s %dx%d jpeg_ruins=%d" % (len(avi.frames), len(avi.frames) * avi.usec / 1e6, avi.width, avi.height, bad))
    avi.close()
    return len(avi.frames), bad


def _synthetic(path, frames, tag):
    """Um AVI do mesmo formato do Godot (MJPG 30 qps + PCM 48 kHz estéreo), quadro i = JPEG falso com `tag` e i."""
    strh_v = b"vidsMJPG" + struct.pack("<IHHIIIIIIII", 0, 0, 0, 0, 1, 30, 0, frames, 0, 0, 0)
    strf_v = struct.pack("<IiiHH4sIiiII", 40, 64, 36, 1, 24, b"MJPG", 0, 0, 0, 0, 0)
    strh_a = b"auds\0\0\0\0" + struct.pack("<IHHIIIIIIII", 0, 0, 0, 0, 4, 192000, 0, frames * 1600, 12288, 0xFFFFFFFF, 4)
    strf_a = struct.pack("<HHIIHH", 1, 2, 48000, 192000, 4, 16)

    def chunk(cid, data):
        return cid + struct.pack("<I", len(data)) + data + (b"\0" if len(data) & 1 else b"")

    def lst(kind, data):
        return b"LIST" + struct.pack("<I", 4 + len(data)) + kind + data

    avih = struct.pack("<IIIIIIIIII", 33333, 0, 0, 0x10, frames, 0, 2, 0, 64, 36) + b"\0" * 16
    hdrl = lst(b"hdrl", chunk(b"avih", avih) + lst(b"strl", chunk(b"strh", strh_v) + chunk(b"strf", strf_v)
               + lst(b"odml", chunk(b"dmlh", struct.pack("<I", frames)))) + lst(b"strl", chunk(b"strh", strh_a) + chunk(b"strf", strf_a)))
    movi = b"".join(chunk(b"00db", b"\xff\xd8" + ("%s-%04d" % (tag, i)).encode() + b"\xff\xd9")
                    + chunk(b"01wb", bytes([i % 251]) * 6400) for i in range(frames))
    body = b"AVI " + hdrl + lst(b"movi", movi)
    with open(path, "wb") as f:
        f.write(b"RIFF" + struct.pack("<I", len(body) + 4096) + body)  # o RIFF do Godot pode dizer mais do que tem


def selftest():
    fails = []

    def ok(what, got, want):
        print(("ok   - " if got == want else "FAIL - ") + what + ("" if got == want else ": esperado %r veio %r" % (want, got)))
        if got != want:
            fails.append(what)

    with tempfile.TemporaryDirectory() as tmp:
        src = os.path.join(tmp, "bruto.avi")
        _synthetic(src, 90, "a")
        marks = os.path.join(tmp, "marcas.txt")
        with open(marks, "w", encoding="utf-8", newline="\n") as m:
            m.write("01-menu.avi 10 40\n02-praca.avi 50 90\n03-vazia.avi 89 90\n")
        made = split(src, marks, tmp)
        ok("um arquivo por cena (a vazia não sai)", [os.path.basename(p) for p in made], ["01-menu.avi", "02-praca.avi"])
        menu = Avi(made[0])
        ok("o corte tem os quadros [início, fim)", len(menu.frames), 30)
        ok("o 1º quadro do corte é o do início", menu.read(menu.frames[0][0][1] + 2, 6), b"a-0010")
        ok("o último é o anterior ao fim", menu.read(menu.frames[-1][0][1] + 2, 6), b"a-0039")
        ok("cada quadro leva o áudio dele", menu.read(menu.frames[0][1][1], 1), bytes([10]))
        ok("avih conta os quadros do corte", struct.unpack_from("<I", menu.hdrl, menu.hdrl.find(b"avih") + 24)[0], 30)
        strh_a = menu.hdrl.find(b"auds")
        ok("o áudio conta as amostras do corte", struct.unpack_from("<I", menu.hdrl, strh_a + 32)[0], 30 * 1600)
        ok("dmlh conta os quadros do corte", struct.unpack_from("<I", menu.hdrl, menu.hdrl.find(b"dmlh") + 8)[0], 30)
        menu.close()
        other = os.path.join(tmp, "outro.avi")
        _synthetic(other, 20, "b")
        joined = os.path.join(tmp, "reel.avi")
        join(joined, made + [other])
        whole = Avi(joined)
        ok("o arquivo único soma as cenas", len(whole.frames), 30 + 40 + 20)
        ok("na ordem das cenas", [whole.read(whole.frames[i][0][1] + 2, 6) for i in (0, 30, 70)], [b"a-0010", b"a-0050", b"b-0000"])
        with open(joined, "rb") as f:
            data = f.read()
        ok("o RIFF diz o tamanho do arquivo", struct.unpack_from("<I", data, 4)[0], len(data) - 8)
        idx = data.find(b"idx1")
        movi = data.find(b"movi")
        first = struct.unpack_from("<4sIII", data, idx + 8)
        ok("o índice aponta o 1º quadro (relativo ao movi)", data[movi + first[2]:movi + first[2] + 4], b"00db")
        ok("o índice tem vídeo e áudio de cada quadro", struct.unpack_from("<I", data, idx + 4)[0] // 16, 90 * 2)
        whole.close()
        ok("info lê o resultado sem JPEG ruim", info(joined), (90, 0))
        bad = os.path.join(tmp, "grande.avi")
        _synthetic(bad, 4, "c")
        tiny, first = Avi(bad), Avi(src)
        tiny.width = 1280
        try:
            write(os.path.join(tmp, "x.avi"), [(first, range(2)), (tiny, range(2))])
            ok("tamanhos diferentes não se juntam", "juntou", "recusou")
        except ValueError:
            ok("tamanhos diferentes não se juntam", "recusou", "recusou")
        tiny.close()
        first.close()
    print("reel_avi selftest: %s" % ("OK" if not fails else "%d falha(s)" % len(fails)))
    return 1 if fails else 0


def main(argv):
    if len(argv) >= 4 and argv[1] == "split":
        split(argv[2], argv[3], argv[4] if len(argv) > 4 else ".")
        return 0
    if len(argv) >= 4 and argv[1] == "join":
        join(argv[2], argv[3:])
        return 0
    if len(argv) == 3 and argv[1] == "info":
        return 1 if info(argv[2])[1] else 0
    if len(argv) == 2 and argv[1] == "selftest":
        return selftest()
    print(__doc__, file=sys.stderr)
    return 2


if __name__ == "__main__":
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(encoding="utf-8")  # o console do Windows é cp1252
    sys.exit(main(sys.argv))
