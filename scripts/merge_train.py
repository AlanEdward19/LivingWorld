# -*- coding: utf-8 -*-
"""Trem de merge (#1329). Uso e regras: scripts/merge-train.sh. Os números do mundo: scripts/train_numbers.py.

O trem não guarda estado: cada junção leva no commit `Train-PR: <n> <sha aprovado>` (e `Train-Contains:` para as PRs que vieram inteiras
dentro dela), e `--merge`/`--blame` releem isso do sha exato que recebem, nunca do corpo da PR do trem, que qualquer um com acesso edita.
"""
import datetime
import json
import os
import re
import shutil
import stat
import subprocess
import sys
import tempfile
import time

import train_numbers as numbers

ROOT = os.getcwd()
CHECKS = ("gate", "client", "integration")
BASH = shutil.which("bash") or "bash"  # no Windows, "bash" sozinho acha antes o do WSL
CONTRACT = re.compile(r"tests/contracts/[^/]+\.json")
RED = ("failure", "timed_out", "startup_failure")
MEMBER = re.compile(r"^Train-(PR|Contains): (\d+) ([0-9a-f]{40})$", re.M)


class Stop(Exception):
    """Para tudo, com o motivo."""
    code = 1


class Failed(Stop):
    """O gh não respondeu com sucesso. `http` é o código do GitHub, ou 0 (sem rede, tempo esgotado)."""

    def __init__(self, path, stderr):
        got = re.search(r"\(HTTP (\d{3})\)", stderr)
        self.http = int(got.group(1)) if got else 0
        super().__init__("gh api %s falhou: %s" % (path, safe(stderr.strip()[-300:], 300)))


class After(Stop):
    """O merge foi pedido e algo não confere: não é para repetir às cegas."""
    code = 4


def safe(text, limit=200):
    """Texto de fora (nome de arquivo, de teste, chave de JSON) para o terminal e o corpo: sem controle, menção nem citação de issue."""
    text = re.sub(r"[^\w .,:;/()\[\]=+<>|\-]", "?", str(text))
    return re.sub(r"(?i)\bgh-(?=\d)", "gh ", text.replace("://", ":"))[:limit]


def say(text):
    print(text, flush=True)


# ---------------------------------------------------------------- git e gh

def run(argv, cwd=None, env=None, check=True, stdin=None, timeout=None):
    done = subprocess.run(argv, timeout=timeout, cwd=cwd or ROOT, env=dict(os.environ, **(env or {})), input=stdin, stdout=subprocess.PIPE,
                          stderr=subprocess.PIPE, encoding="utf-8", errors="replace")
    if check and done.returncode != 0:
        raise Stop("%s falhou (%d): %s" % (" ".join(argv[:4]), done.returncode, done.stderr.strip()[-600:]))
    return done


def git(*args, **kw):
    return run(["git", "-c", "gc.auto=0", "-c", "core.quotePath=false", "-c", "rerere.enabled=false"] + list(args), **kw)


def out(*args, **kw):
    return git(*args, **kw).stdout.strip()


def gh(path, method=None, body=None, absent_ok=False, raw=False):
    """Um pedido REST. Devolve o JSON (ou o texto, com raw). Com absent_ok, 404 vira None; qualquer outro erro sempre levanta Failed."""
    fake = os.environ.get("LW_TRAIN_GH")  # só o teste usa: um gh falso em Python
    argv = [sys.executable, fake] if fake else ["gh"]
    argv += ["api", path] + (["-X", method] if method else []) + (["--input", "-"] if body is not None else [])
    try:
        done = run(argv, check=False, stdin=json.dumps(body) if body is not None else None, timeout=120)
        if raw and done.returncode != 0 and "--allow-escape-sequences" in done.stderr:  # gh recente: log com cor só sai com a opção
            done = run(argv + ["--allow-escape-sequences"], check=False, timeout=120)
    except subprocess.TimeoutExpired:
        raise Failed(path, "sem resposta em 120 s")
    if done.returncode != 0:
        error = Failed(path, done.stderr)
        if absent_ok and error.http == 404:
            return None
        raise error
    if raw:
        return done.stdout
    try:
        return json.loads(done.stdout or "null")
    except ValueError:
        raise Failed(path, "a resposta veio cortada")


def pages(path):
    """Todas as páginas de uma lista."""
    got, page = [], 1
    while True:
        part = gh("%s%sper_page=100&page=%d" % (path, "&" if "?" in path else "?", page))
        part = part.get("check_runs", part) if isinstance(part, dict) else part
        got += part
        if len(part) < 100:
            return got
        page += 1


def repo():
    if not repo.name:
        repo.name = os.environ.get("GITHUB_REPOSITORY") or gh("repos/{owner}/{repo}")["full_name"]
    return "repos/" + repo.name


repo.name = ""


def ours(pr):
    """O ramo da PR é deste repositório, e não de um fork? (O GitHub não diferencia maiúsculas no nome.)"""
    return ((pr["head"]["repo"] or {}).get("full_name") or "").lower() == repo.name.lower()


def main_tip():
    line = out("ls-remote", "origin", "refs/heads/main").split()
    if not line:
        raise Stop("o origin não tem main")
    return line[0]


def fetch(shas):
    missing = [s for s in dict.fromkeys(shas) if git("cat-file", "-e", s + "^{commit}", check=False).returncode != 0]
    if missing:
        git("fetch", "-q", "--no-tags", "origin", *missing)


def is_ancestor(a, b):
    code = git("merge-base", "--is-ancestor", a, b, check=False).returncode
    if code not in (0, 1):
        raise Stop("não consegui comparar %s com %s" % (a[:10], b[:10]))
    return code == 0


def show(sha, path):
    done = git("show", "%s:%s" % (sha, path), check=False)
    return done.stdout if done.returncode == 0 else None


def commits(sha, main):
    return set(out("rev-list", sha, "^" + main).split())


def touched(sha, main):
    return [p for p in out("diff", "--name-only", "-z", "%s...%s" % (main, sha)).split("\0") if p]


# ---------------------------------------------------------------- quem pode entrar

class Members:
    """As PRs abertas do repositório e as recusas de cada pedida."""

    def __init__(self, asked, main):
        self.asked, self.main, self.refused, self.doubts = asked, main, [], {}
        self.open = {p["number"]: p for p in pages(repo() + "/pulls?state=open")}
        # Trem velho repete commits de todo mundo, e fork qualquer um abre apontando para um commit nosso: nenhum dos dois diz nada aqui.
        self.others = {n: p for n, p in self.open.items() if not p["head"]["ref"].startswith("train/")
                       and ours(p)}

    def refuse(self, n, why):
        self.refused.append((n, why))
        say("recusada #%d: %s" % (n, why))

    def check(self):
        good = []
        for n, sha in self.asked:
            pr = self.open.get(n)
            if pr is None:
                self.refuse(n, "não está aberta")
            elif pr["head"]["sha"] != sha:
                self.refuse(n, "mudou de ponta desde a aprovação (aprovada %s, agora %s)" % (sha[:10], pr["head"]["sha"][:10]))
            elif pr["base"]["ref"] != "main":
                self.refuse(n, "não aponta para a main")
            elif pr["draft"]:
                self.refuse(n, "está em rascunho")
            elif pr["head"]["ref"].startswith("train/"):
                self.refuse(n, "é um trem, não uma PR de trabalho")
            else:
                good.append((n, sha))
        fetch([p["head"]["sha"] for p in self.others.values()] + [sha for _, sha in good])
        self.own, self.line = {}, {}
        for n, sha in [(n, p["head"]["sha"]) for n, p in self.others.items()] + good:
            self.own[n] = commits(sha, self.main)
            self.line[n] = set(out("rev-list", "--first-parent", sha, "^" + self.main).split())
        return [c for c in good if self.healthy(*c)]

    def healthy(self, n, sha):
        if is_ancestor(sha, self.main):
            self.refuse(n, "já está inteira na main")
            return False
        checks = latest(pages("%s/commits/%s/check-runs" % (repo(), sha)))
        state = {c: checks[c]["conclusion"] or checks[c]["status"] for c in CHECKS if c in checks}
        red = [c for c, v in state.items() if v in RED]
        if red:
            self.refuse(n, "reprova sozinha em " + ", ".join(red))
            return False
        off = ["%s (%s)" % (c, state.get(c, "ausente")) for c in CHECKS if state.get(c) != "success"]
        if off:
            say("aviso: a #%d ainda não tem o verde de %s" % (n, ", ".join(off)))
        return True

    def carriers(self, prs):
        """Recusa de `prs` quem carrega commit de outra PR aberta que não entra inteira. Devolve as que ficam."""
        prs = list(prs)
        while True:  # recusar uma pode deixar outra com commits de fora
            inside = {n for n, _ in prs}
            bad = [(n, sha, m) for n, sha in prs for m in [self.alien(n, sha, inside)] if m]
            for n, sha, m in bad:
                self.refuse(n, "carrega parte da #%d, que não entra inteira (ponta %s)" % (m, self.others[m]["head"]["sha"][:10]))
                prs.remove((n, sha))
            if not bad:
                return prs

    def alien(self, n, sha, inside):
        """A PR de quem `n` carrega commits sem a ponta, ou None. O dono de um commit é quem o tem na linha principal (primeiro pai):
        quem o recebeu por merge carrega o alheio. Se está na linha das duas (um ramo saiu do outro), a de cima é a que aponta para o
        ramo da de baixo; sem isso não dá para saber, e só avisa."""
        whole = [m for m, p in self.others.items() if m != n and p["head"]["sha"] in self.own[n]]
        for m, pr in self.others.items():
            shared = self.own[n] & self.own[m]
            if m == n or m in inside or m in whole or not shared or sha in self.own[m] or self.above(m, n):
                continue
            if any(shared <= self.own[w] for w in whole):
                continue  # base comum, de uma terceira que `n` traz inteira
            if (shared & self.line[m]) - self.line[n]:
                return m
            if shared & self.line[m] and (n, m) not in self.doubts:
                self.doubts[n, m] = "a #%d e a #%d têm commits em comum e não dá para saber de quem são; confira se a #%d não leva trabalho da outra" % (n, m, n)
                say("aviso: " + self.doubts[n, m])
        return None

    def above(self, m, n):
        """`m` está empilhada em cima de `n`, seguindo a base de cada PR?"""
        by_ref, seen = {p["head"]["ref"]: k for k, p in self.others.items()}, set()
        while m in self.others and m not in seen:
            seen.add(m)
            base = self.others[m]["base"]["ref"]
            if base == self.open[n]["head"]["ref"]:
                return True
            m = by_ref.get(base)
        return False

    def contained(self, n):
        """As outras PRs abertas que `n` traz inteiras."""
        return [(m, p["head"]["sha"]) for m, p in sorted(self.others.items()) if m != n and p["head"]["sha"] in self.own[n]]


# ---------------------------------------------------------------- a árvore do trem

def is_link(path):
    """Symlink, ou qualquer reparse point do Windows (junction inclusive, que o `islink` do Python 3.9 não vê)."""
    info = os.lstat(path)
    return stat.S_ISLNK(info.st_mode) or bool(getattr(info, "st_file_attributes", 0) & 0x400)


def unlink_links(top):
    """Desfaz os links dentro de `top` sem entrar neles: apagar através de um esvaziaria a pasta de outra pessoa."""
    pending = [top]
    while pending:
        with os.scandir(pending.pop()) as entries:
            for entry in entries:
                if is_link(entry.path):
                    try:
                        os.unlink(entry.path)
                    except OSError:
                        os.rmdir(entry.path)  # no Windows, link de pasta sai por rmdir, que só tira o link
                elif entry.is_dir(follow_symlinks=False):
                    pending.append(entry.path)


def writable_again(remove, path, _):
    os.chmod(path, stat.S_IWRITE)
    remove(path)


class Tree:
    """Um worktree temporário só do trem, apagado no fim (só ele: nunca `worktree prune`)."""

    def __init__(self, base):
        self.home = tempfile.mkdtemp(prefix="lw-train-")
        self.dir = os.path.join(self.home, "w")
        self.base = base
        git("worktree", "add", "-q", "--detach", self.dir, base)
        self.numbers = False  # números a regravar
        self.done = []  # [(PR, sha)]
        self.heads = []

    def __enter__(self):
        return self

    def __exit__(self, *_):
        # Nunca `worktree remove` com a pasta cheia: no Windows ele segue junction e apaga o conteúdo do destino. Ele só recebe a pasta
        # com o `.git` dentro (sem a pasta, o git no Windows não acha o registro).
        why = ""
        for attempt in range(3):
            try:
                unlink_links(self.home)
                for name in os.listdir(self.dir):
                    path = os.path.join(self.dir, name)
                    if name != ".git":
                        shutil.rmtree(path, onerror=writable_again) if os.path.isdir(path) else writable_again(os.remove, path, None)
                git("worktree", "remove", "--force", self.dir)
                shutil.rmtree(self.home, onerror=writable_again)
                return
            except (OSError, Stop) as e:
                why = str(e)
                if attempt < 2:
                    time.sleep(2)  # um processo do dotnet pode ainda segurar a pasta no Windows
        say("aviso: não consegui apagar %s (%s). Desfaça os links dentro dela antes de apagar à mão" % (self.home, safe(why)))

    def git(self, *args, **kw):
        return git(*args, cwd=self.dir, **kw)

    def head(self):
        return out("rev-parse", "HEAD", cwd=self.dir)

    def text(self, stage, path):
        done = self.git("show", ":%d:%s" % (stage, path), check=False)
        return done.stdout if done.returncode == 0 else None

    def merge_text(self, base, ours, theirs):
        names = []
        for i, text in enumerate((ours, base, theirs)):
            names.append(os.path.join(self.home, "m%d" % i))
            with open(names[-1], "w", encoding="utf-8", newline="\n") as fh:
                fh.write(text)
        done = git("merge-file", "-p", *names, check=False)
        return done.stdout if done.returncode == 0 else None

    def resolve(self, path):
        """Resolve um conflito que a ferramenta refaz depois. Devolve None, ou o motivo de ser conflito de gente."""
        base, ours, theirs = (self.text(i, path) for i in (1, 2, 3))
        if path in numbers.NUMBERS:
            if None in (base, ours, theirs):
                return "criado ou apagado de um lado só"
            try:
                merged = numbers.merge(path, base, ours, theirs, self.merge_text)
            except numbers.Conflict as e:
                return "campo que a regravação não refaz: " + safe(e or "?")
            if path == numbers.RULE_OFF and numbers.leaves(path, ours).keys() != numbers.leaves(path, theirs).keys():
                return "uma das duas cria ou tira uma regra desligável"
            self.numbers = True
        elif CONTRACT.fullmatch(path):
            return "contrato gravado: junte a main nesta PR e refaça o arquivo pelo teste que o grava"
        else:
            return "código"
        with open(os.path.join(self.dir, path), "w", encoding="utf-8", newline="\n") as fh:
            fh.write(merged)
        self.git("add", "--", path)
        return None

    def add(self, n, sha, contains=()):
        """Junta uma PR. Devolve [] ou os conflitos [(arquivo, motivo)], com a árvore como estava antes."""
        before = self.numbers
        old = self.head()
        message = "Trem: junta #%d\n\nTrain-PR: %d %s\n%s" % (n, n, sha, "".join("Train-Contains: %d %s\n" % c for c in contains))
        done = self.git("merge", "--no-ff", "--no-commit", sha, check=False)
        broken = [p for p in out("diff", "--name-only", "--diff-filter=U", "-z", cwd=self.dir).split("\0") if p]
        if done.returncode != 0 and not broken:
            raise Stop("git merge da #%d falhou sem conflito: %s" % (n, done.stderr.strip()[-400:]))
        bad = [(p, why) for p in broken for why in [self.resolve(p)] if why]
        if bad:
            self.git("merge", "--abort")
            self.numbers = before
            return bad
        if git("rev-parse", "-q", "--verify", "MERGE_HEAD", cwd=self.dir, check=False).returncode != 0:
            return []  # já veio inteira dentro de outra do trem: nada a juntar
        self.git("commit", "-q", "--no-edit", "--cleanup=verbatim", "-F", "-", stdin=message)
        if self.head() == old:
            raise Stop("a junção da #%d não virou commit" % n)
        self.heads.append((n, sha))
        return []

    # -------- regravação

    def declares(self, sha):
        """A PR mudou algum número que a ferramenta regrava?"""
        fork = out("merge-base", self.base, sha)
        return any(numbers.regenerable(p, f) for p in numbers.NUMBERS for f, _, _ in numbers.diff(p, show(fork, p), show(sha, p)))

    def rule_off(self):
        """As PRs regravaram o mundo sem uma regra que já existia (e nenhuma cria ou tira regra)? Então o conjunto também precisa."""
        moved = False
        for _, sha in self.heads:
            fork = out("merge-base", self.base, sha)
            old, new = (numbers.leaves(numbers.RULE_OFF, show(s, numbers.RULE_OFF)) for s in (fork, sha))
            if old.keys() != new.keys():
                return False
            moved = moved or old != new
        return moved

    def needs_refresh(self):
        return self.numbers or any(self.declares(sha) for _, sha in self.heads)

    def script(self, *argv):
        """Um script do repositório nesta árvore. Devolve (código, saída)."""
        # sem processos do dotnet segurando a pasta depois, e com os avisos do refresh em UTF-8 também no Windows
        env = dict(os.environ, MSBUILDDISABLENODEREUSE="1", UseSharedCompilation="false", PYTHONIOENCODING="utf-8")
        log = os.path.join(self.home, "log")
        with open(log, "wb") as fh:
            code = subprocess.run([BASH] + list(argv), cwd=self.dir, env=env, stdout=fh, stderr=subprocess.STDOUT).returncode
        with open(log, encoding="utf-8", errors="replace") as fh:
            return code, fh.read()

    def refresh(self):
        """Regrava uma vez o que o conjunto precisa e confere que só mudou o que podia. Levanta Stop se algo estourar."""
        if self.needs_refresh():
            argv = ["scripts/refresh-world-hashes.sh"] + (["--rule-off"] if self.rule_off() else [])
            say("regravando os números do conjunto: bash %s" % " ".join(argv))
            code, log = self.script(*argv)
            if code != 0:
                raise Stop("VERMELHO: a regravação do conjunto falhou:\n" + tail(log))
            off = [safe(l) for l in log.splitlines() if l.startswith("ATENÇÃO")]
            if off:
                raise Stop("VERMELHO: o mundo com uma regra desligada não é o gravado, e nenhuma PR do trem o regravou:\n  " + "\n  ".join(off))
            for path in self.changed():
                bad = numbers.outside(path, self.old(path), self.now(path))
                if bad:
                    raise Stop("VERMELHO: a regravação mexeu no que o trem não regrava: %s (%s)" % (safe(path), safe(", ".join(bad))))
        if self.changed():
            self.git("add", "-u")
            self.git("commit", "-q", "-F", "-", stdin="Trem: números do mundo regravados uma vez para o conjunto\n\nTrain-Refresh: sim\n")

    def changed(self):
        return [p for p in out("diff", "--name-only", "-z", "HEAD", cwd=self.dir).split("\0") if p]

    def old(self, path):
        done = self.git("show", "HEAD:" + path, check=False)
        return done.stdout if done.returncode == 0 else None

    def now(self, path):
        try:
            with open(os.path.join(self.dir, path), encoding="utf-8") as fh:
                return fh.read()
        except OSError:
            return None


def tail(log, lines=25):
    named = [l for l in log.splitlines() if re.search(r"\[FAIL\]|^\s*Failed |error |Assert|passa de|excede", l)]
    return "\n".join("  " + safe(l) for l in (named or log.splitlines())[-lines:])


# ---------------------------------------------------------------- montar e abrir

def build(tree, members, prs):
    """Junta em ordem; a que tem conflito de gente sai e as outras seguem."""
    left = []
    for n, sha in prs:
        bad = tree.add(n, sha, members.contained(n))
        if not bad:
            tree.done.append((n, sha))
            continue
        files = {p for p, _ in bad}
        alone = git("merge-tree", "--write-tree", "--name-only", "--no-messages", tree.base, sha, check=False)
        with_main = files & set(alone.stdout.splitlines()[1:]) if alone.returncode == 1 else set()
        if with_main:
            who = "a main"
        else:
            rivals = ["#%d" % m for m, s in tree.done if files & set(touched(s, tree.base))]
            who = ", ".join(rivals) or "o conjunto"
        left.append((n, "conflito com %s em %s" % (who, "; ".join("%s (%s)" % (safe(p), w) for p, w in bad))))
        say("fora do trem #%d: %s" % left[-1])
    return left


def closes(prs):
    """As issues que os corpos destas PRs fecham, pela mesma regra do close-issues.yml. Só números saem daqui."""
    found = {}
    for n, _ in prs:
        pr = gh("%s/pulls/%d" % (repo(), n))
        body = pr.get("body") or ""
        if pr["base"]["ref"] != "main":  # o GitHub não a dá por mesclada com o trem, nem fecha o que ela cita
            say("aviso: a #%d vem dentro de outra, mas aponta para outro ramo: continua aberta, e o trem não fecha as issues dela" % n)
            continue
        lines = "\n".join(l for l in body.splitlines() if re.search(r"clos|fix|resolv", l, re.I))
        if not lines:
            continue
        done = run([BASH, "scripts/close-issues-from-pr.sh", "--list"], env={"PR_BODY": lines})
        for issue in map(int, done.stdout.split()):
            found.setdefault(issue, []).append(n)
    real = {}
    for issue, by in sorted(found.items()):
        data = gh("%s/issues/%d" % (repo(), issue), absent_ok=True)
        if data is None or "pull_request" in data or data["state"] != "open":
            say("aviso: a #%d, citada pela %s, não é uma issue aberta; fica fora do corpo" % (issue, ", ".join("#%d" % b for b in by)))
        else:
            real[issue] = by
    return real


def moved_numbers(tree, head):
    """[(arquivo, campo, main, trem, nota)] de cada número gravado que o trem muda na main."""
    rows = []
    paths = [p for p in out("diff", "--name-only", "-z", tree.base, head).split("\0") if p]
    for path in paths:
        if path not in numbers.NUMBERS and not re.match(r"tests/(golden|baselines)/.*\.json$", path):
            continue
        by_pr = [(n, numbers.leaves(path, show(sha, path))) for n, sha in tree.done]
        for field, before, after in numbers.diff(path, show(tree.base, path), show(head, path)):
            same = [n for n, got in by_pr if got.get(field) == after]
            note = " ".join("PR %d" % n for n in same) or "só no conjunto"
            rows.append((path, field, before, after, note))
    return rows


def value(v):
    text = "-" if v is None else safe(v, 80)
    return text[:12] if re.fullmatch(r"[0-9a-f]{64}", text) else text


def describe(tree, inside, left, doubts, issues, rows):
    text = ["%d PRs entram juntas, com uma rodada de CI para o conjunto (#1329). Cada uma foi juntada com merge, no sha aprovado." % len(tree.done), "",
            "| PR | sha aprovado |", "|---|---|"]
    text += ["| #%d | `%s` |" % c for c in tree.done]
    extra = [c for c in inside if c not in tree.done]
    if extra:
        text += ["", "Vêm inteiras dentro delas:", ""] + ["- #%d `%s`" % c for c in extra]
    if left:
        text += ["", "Ficaram de fora:", ""] + ["- #%d: %s" % (n, re.sub(r"#(?=\d)", "PR ", why)) for n, why in left]
    if doubts:
        text += ["", "**Confira antes do merge:**", ""] + ["- " + why for why in doubts]
    text += ["", "**Issues.**"] + (["Closes #%d" % i for i in issues] if issues else ["Nenhuma das PRs fecha issue."])
    text += ["", "**Números do mundo.**"]
    grew = [(f, a, b) for _, f, a, b, _ in rows if f.endswith("/BytesPerAliveNpcPerYear") and isinstance(a, (int, float))
            and isinstance(b, (int, float)) and b > a]
    if grew:
        text += ["", "**Atenção: o disco gasto por pessoa SUBIU.** Alguém precisa aceitar isso antes do merge:", ""]
        text += ["- %s pessoas: %.0f -> %.0f bytes por pessoa por ano (+%.1f%%)" % (safe(f.split("/")[0]), a, b, 100 * (b - a) / a if a else 100)
                 for f, a, b in grew] + [""]
    if rows:
        text += ["%d mudaram em relação à main. \"Só no conjunto\" é o valor que nenhuma PR tinha sozinha." % len(rows), "",
                 "<details><summary>Lista</summary>", "", "```"]
        size = sum(map(len, text))
        for i, (path, field, a, b, note) in enumerate(rows):
            line = "%s %s: %s -> %s (%s)" % (safe(path), safe(field), value(a), value(b), note)
            size += len(line) + 1
            if size > 55000:  # o GitHub aceita 65.536 caracteres
                text.append("... e mais %d (ver o diff)" % (len(rows) - i))
                break
            text.append(line)
        text += ["```", "", "</details>"]
    else:
        text.append("Nenhum mudou.")
    text += ["", "Para mesclar, com o CI verde: `bash scripts/merge-train.sh --merge <esta PR>:<sha da ponta>`.",
             "Se ficar vermelho: `bash scripts/merge-train.sh --blame <esta PR>:<sha da ponta>`."]
    return "\n".join(text) + "\n"


def read_members(base, head):
    """As PRs de um trem, lidas dos commits de junção: ([(n, sha)] todas, [(n, sha)] só as pedidas). Só a linha principal conta."""
    everyone, asked = [], []
    for commit in reversed(out("rev-list", "--first-parent", head, "^" + base).split()):
        parents = out("show", "-s", "--format=%P", commit).split()
        body = out("show", "-s", "--format=%B", commit)
        found = [(k, int(n), sha) for k, n, sha in MEMBER.findall(body)]
        mine = [(n, sha) for k, n, sha in found if k == "PR"]
        if len(parents) == 2 and len(mine) == 1 and mine[0][1] == parents[1] and body.startswith("Trem: junta #"):
            asked += mine
            everyone += [(n, sha) for _, n, sha in found]
        elif not (len(parents) == 1 and "Train-Refresh: sim" in body and not found):
            raise Stop("o commit %s não é do trem: alguém escreveu no ramo dele" % commit[:10])
    if not asked:
        raise Stop("%s não é a ponta de um trem" % head[:10])
    return list(dict.fromkeys(everyone)), asked


def still_same(prs):
    """As PRs que não estão mais abertas na ponta aprovada."""
    bad = []
    for n, sha in prs:
        pr = gh("%s/pulls/%d" % (repo(), n))
        if pr["state"] != "open" or pr["head"]["sha"] != sha:
            bad.append("#%d (%s, ponta %s; aprovada %s)" % (n, pr["state"], pr["head"]["sha"][:10], sha[:10]))
    return bad


def assemble(asked, dry, refresh, name):
    main = main_tip()
    fetch([main])
    say("main em %s" % main[:10])
    members = Members(asked, main)
    prs = members.carriers(members.check())
    while True:
        if not prs:
            raise Stop("nenhuma PR pode entrar no trem")
        with Tree(main) as tree:
            left = build(tree, members, prs)
            # Quem caiu agora pode ter deixado commits dentro de quem ficou: tira as afetadas e monta de novo, com chance para todas as outras.
            clean = members.carriers(tree.done)
            if clean != tree.done:
                gone = {n for n, _ in tree.done} - {n for n, _ in clean}
                prs = [c for c in prs if c[0] not in gone]
                say("montando de novo sem " + ", ".join("#%d" % n for n in sorted(gone)))
                continue
            kept = {n for n, _ in tree.done}
            doubts = [why for (n, _), why in members.doubts.items() if n in kept]
            return finish(tree, members.refused + left, doubts, dry, refresh, name)


def finish(tree, left, doubts, dry, refresh, name):
    """Com as junções feitas: regrava, descreve e abre (ou só mostra)."""
    if not tree.done:
        raise Stop("nenhuma PR sobrou no trem")
    for n, _ in tree.done:
        say("no trem #%d" % n)
    pending = False
    if refresh:
        tree.refresh()
    else:
        pending = tree.needs_refresh()
        say("regravação: " + ("faria agora: números do mundo" if pending else "não precisa"))
    main, head = tree.base, tree.head()
    everyone = read_members(main, head)[0]
    left = [(n, why) for n, why in left if n not in dict(everyone)]  # a que saiu pode ter vindo inteira dentro de outra
    rows = moved_numbers(tree, head)
    issues = closes(everyone)
    title = "Trem de merge: " + ", ".join("#%d" % n for n, _ in tree.done)
    body = describe(tree, everyone, left, doubts, issues, rows)
    branch = "train/" + name
    if dry:
        say("\n--- ramo %s (%s), %d arquivos mudam na main\n--- título: %s\n--- corpo%s:\n%s--- fim (dry-run: nada foi escrito no GitHub)"
            % (branch, head[:10], len(out("diff", "--name-only", main, head).splitlines()), title,
               " (números antes da regravação)" if pending else "", body))
        return 3 if left else 0
    if main_tip() != main:
        raise Stop("a main andou enquanto o trem era montado; rode de novo")
    bad = still_same(everyone)
    if bad:
        raise Stop("mudou enquanto o trem era montado: " + ", ".join(bad))
    git("push", "-q", "origin", "%s:refs/heads/%s" % (head, branch))
    try:
        pr = gh(repo() + "/pulls", "POST", {"title": title, "head": branch, "base": "main", "body": body})
    except Failed as e:
        raise Stop("%s\no ramo %s já subiu, em %s. Veja no GitHub se a PR dele abriu; se não, apague o ramo com `git push origin --delete %s` "
                   "e rode de novo" % (e, branch, head, branch))
    say("trem aberto: #%d %s\nquando o CI terminar: bash scripts/merge-train.sh --merge %d:%s" % (pr["number"], head, pr["number"], head))
    return 3 if left else 0


# ---------------------------------------------------------------- mesclar

def train_pr(n, sha):
    pr = gh("%s/pulls/%d" % (repo(), n))
    if pr["head"]["sha"] != sha:
        raise Stop("o trem #%d mudou de ponta: %s" % (n, pr["head"]["sha"][:10]))
    if not pr["head"]["ref"].startswith("train/") or pr["base"]["ref"] != "main" or not ours(pr):
        raise Stop("a #%d não é um trem deste repositório para a main" % n)
    if pr["state"] != "open" or pr["draft"]:
        raise Stop("o trem #%d não está aberto, ou está em rascunho" % n)
    return pr


def latest(runs):
    """A execução mais nova de cada check do GitHub Actions."""
    newest = {}
    for r in sorted(runs, key=lambda r: r["id"]):
        if r["app"]["slug"] == "github-actions":
            newest[r["name"]] = r
    return newest


def verify_joins(main, head):
    """Refaz cada junção e confere que o trem só tem o que as PRs e a ferramenta puseram. A mensagem do commit não prova nada."""
    chain = list(reversed(out("rev-list", "--first-parent", head, "^" + main).split()))
    with Tree(main) as tree:
        for commit in chain:
            parents = out("show", "-s", "--format=%P", commit).split()
            if len(parents) == 1:
                if commit != head:
                    raise Stop("há commit no trem depois da regravação")
                compare(parents[0], commit, "a regravação")
                continue
            for _, m, sha in MEMBER.findall(out("show", "-s", "--format=%B", commit)):
                if not is_ancestor(sha, parents[1]):
                    raise Stop("a junção %s diz conter a #%s, e não contém" % (commit[:10], m))
            tree.git("checkout", "-q", "--detach", parents[0])
            if tree.add(0, parents[1]):
                raise Stop("a junção %s tem conflito de código resolvido à mão" % commit[:10])
            compare(tree.head(), commit, "a junção")


def compare(expected, commit, what):
    """`commit` só pode diferir de `expected` nos campos que a ferramenta regrava."""
    for line in out("diff", "--raw", "--no-renames", "--no-abbrev", expected, commit).splitlines():
        info, path = line.split("\t", 1)
        old, new, _, _, status = info[1:].split()
        bad = ["o arquivo"] if status != "M" or old != new else numbers.outside(path, show(expected, path), show(commit, path))
        if bad:
            raise Stop("%s %s muda o que o trem não regrava: %s (%s)" % (what, commit[:10], safe(path), safe(", ".join(bad))))


def merge(n, sha, dry):
    repo()
    train_pr(n, sha)
    main = main_tip()
    fetch([main, sha])
    if not is_ancestor(main, sha):
        raise Stop("a main andou (%s) depois que o trem saiu: monte outro" % main[:10])
    everyone, _ = read_members(main, sha)
    bad = still_same(everyone)
    if bad:
        raise Stop("ponta diferente da aprovada: " + ", ".join(bad))
    checks = latest(pages("%s/commits/%s/check-runs" % (repo(), sha)))
    state = {c: (checks[c]["conclusion"] or checks[c]["status"]) if c in checks else "ausente" for c in CHECKS}
    if any(v != "success" for v in state.values()):
        raise Stop("o CI não está verde em %s: %s" % (sha[:10], ", ".join("%s=%s" % c for c in state.items())))
    verify_joins(main, sha)
    issues = closes(everyone)
    to_main = [m for m, _ in everyone if gh("%s/pulls/%d" % (repo(), m))["base"]["ref"] == "main"]
    say("trem #%d pronto: %s; fecha %s" % (n, ", ".join("#%d" % m for m, _ in everyone), ", ".join("#%d" % i for i in issues) or "nenhuma issue"))
    if dry:
        say("dry-run: não mesclei")
        return 0
    bad = still_same(everyone)
    if bad:
        raise Stop("ponta diferente da aprovada: " + ", ".join(bad))
    if main_tip() != main:
        raise Stop("a main andou agora mesmo: monte outro trem")
    result = put_merge(n, sha)
    say("mesclado em %s" % result[:10])
    problems = []
    try:
        fetch([result])
        parents = out("show", "-s", "--format=%P", result).split()
        if parents != [main, sha]:
            problems.append("ALERTA: a main tinha andado (%s, conferida %s): entrou um conjunto que o CI não testou. Confira o CI da main já"
                            % (parents[0][:10] if parents else "?", main[:10]))
    except Stop as e:
        problems.append("não sei se a main andou antes do merge: %s" % e)
    return settled(to_main, issues, problems)


def patience():
    return time.time() + int(os.environ.get("LW_TRAIN_WAIT", "300"))  # o close-issues.yml leva cerca de um minuto


def put_merge(n, sha):
    """Pede o merge e devolve o commit dele. Sem resposta clara, relê a PR em vez de concluir que não mesclou."""
    try:
        done = gh("%s/pulls/%d/merge" % (repo(), n), "PUT", {"merge_method": "merge", "sha": sha})
        if done.get("merged"):
            return done["sha"]
        raise Stop("o GitHub não mesclou o trem")
    except Failed as e:
        if 400 <= e.http < 500:
            raise Stop("o GitHub recusou o merge: %s" % e)
        say("o pedido de merge ficou sem resposta clara (%s); relendo a PR" % e)
        limit, last = patience(), "a PR ainda não aparece mesclada"
        while True:
            try:
                pr = gh("%s/pulls/%d" % (repo(), n))
                if pr["merged"]:
                    return pr["merge_commit_sha"]
            except Failed as again:
                last = str(again)
            if time.time() >= limit:
                raise After("NÃO SEI se o trem entrou na main: %s. Confira no GitHub antes de repetir" % last)
            time.sleep(10)


def settled(prs, issues, problems):
    """Espera as PRs e as issues fecharem. Erro de leitura é "não sei", nunca "fechou"."""
    limit = patience()
    asks = [("PR #%d" % m, "%s/pulls/%d" % (repo(), m), lambda d: d["merged"]) for m in prs]
    asks += [("issue #%d" % i, "%s/issues/%d" % (repo(), i), lambda d: d["state"] == "closed") for i in issues]
    while True:
        waiting, unknown = [], []
        for name, path, closed in asks:
            try:
                if not closed(gh(path)):
                    waiting.append(name)
            except Failed:
                unknown.append(name)
        if not waiting and not unknown or time.time() >= limit:
            break
        time.sleep(10)
    if waiting:
        problems.append("ainda está aberto: " + ", ".join(waiting))
    if unknown:
        problems.append("não sei se fechou (o GitHub não respondeu): " + ", ".join(unknown))
    if problems:
        raise After("o trem entrou na main, mas:\n  " + "\n  ".join(problems))
    say("conferido: as PRs contidas estão mescladas e as issues fecharam")
    return 0


# ---------------------------------------------------------------- vermelho: de quem é

TEST = re.compile(r"^\s*Failed (LivingWorld\.Tests\.(\w+)\.[\w.+]+)")
CLIENT = re.compile(r"^\s*FAIL ([\w./-]+)(?:::(\w+))?")
SOURCE = re.compile(r"\b((?:src|tests|client|scripts|docs|rules|scenarios|site|\.github)/[\w./-]+\.\w+)")
ERROR = re.compile(r"error|FAIL|REPROVOU|check-docs:|lint:", re.I)


def failures(log):
    """(testes .NET, testes do cliente, arquivos citados em linha de erro) de um log do Actions."""
    tests, client, files = {}, {}, {}
    for line in log.splitlines():
        line = re.sub(r"^\d{4}-\d\d-\d\dT[\d:.]+Z ", "", re.sub(r"\x1b\[[0-9;]*m", "", line)).replace("\\", "/")
        got = TEST.match(line)
        if got:
            tests[got.group(1)] = got.group(2)
        elif CLIENT.match(line):
            client[CLIENT.match(line).group(1)] = CLIENT.match(line).group(2)
        elif ERROR.search(line) and not line.startswith("ok "):
            files.update(dict.fromkeys(SOURCE.findall(line)))
    return tests, client, list(files)


def test_files(tree_sha, tests, client):
    """O arquivo de cada teste que falhou, na árvore do trem."""
    found = []
    listing = out("ls-tree", "-r", "--name-only", tree_sha, "--", "tests", "client/godot/tests").splitlines()
    for name in tests:
        cls = name.rsplit(".", 2)[-2].split("+")[0]
        found += [p for p in listing if p.endswith("/%s.cs" % cls)]
    for name in client:
        stem = os.path.basename(name).replace(".gd", "")
        found += [p for p in listing if p.endswith("/%s.gd" % stem)]
    return found


def follow(prs, guilty):
    """O que pode seguir: sem as culpadas e sem as que trazem uma culpada dentro."""
    bad = dict((n, s) for n, s in prs if n in guilty)
    return [(n, s) for n, s in prs if n not in bad and not any(is_ancestor(g, s) for g in bad.values())]


def report(prs, guilty, sure):
    rest = follow(prs, guilty)
    for n, why in guilty.items():
        say("%s #%d: %s" % ("CULPADA" if sure else "SUSPEITA", n, why))
    if not sure:
        say("é só suspeita: quem prova é o CI do próximo trem, sem ela")
    dragged = [n for n, _ in prs if n not in guilty and n not in dict(rest)]
    if dragged:
        say("saem junto, porque a trazem dentro: " + ", ".join("#%d" % n for n in dragged))
    if rest:
        say("podem seguir: %s\n  bash scripts/merge-train.sh %s" % (", ".join("#%d" % n for n, _ in rest), " ".join("%d:%s" % c for c in rest)))
        say("  (feche este trem antes de abrir o próximo)")
    else:
        say("podem seguir: nenhuma")
    return 0


def read_failures(red):
    """As falhas de vários checks juntas: ({teste: projeto}, {teste do cliente: função}, [arquivo])."""
    tests, client, files = {}, {}, []
    for name, r in red.items():
        try:
            got = failures(gh("%s/actions/jobs/%d/logs" % (repo(), r["id"]), raw=True))
        except Failed as e:
            say("aviso: sem o log de %s (%s)" % (safe(name), e))
            continue
        tests.update(got[0])
        client.update(got[1])
        files += got[2]
    return tests, client, files


def blame(n, sha):
    repo()
    train_pr(n, sha)
    main = main_tip()
    fetch([main, sha])
    base = out("merge-base", main, sha)
    _, prs = read_members(base, sha)
    red = {name: r for name, r in latest(pages("%s/commits/%s/check-runs" % (repo(), sha))).items() if r["conclusion"] in RED + ("cancelled",)}
    if not red:
        raise Stop("nenhum check do trem está vermelho")
    say("vermelhos: " + ", ".join("%s (%s)" % (safe(k), r["conclusion"]) for k, r in sorted(red.items())))
    before = latest(pages("%s/commits/%s/check-runs" % (repo(), base)))
    for name in red:
        if name in before and before[name]["conclusion"] in RED:
            say("aviso: a main já estava vermelha em %s antes do trem; a falha pode não ser de nenhuma PR" % safe(name))
    tests, client, files = read_failures(red)
    for name in list(tests) + list(client):
        say("falhou: " + safe(name))

    # 1. A PR que, sozinha no sha aprovado, já reprova no mesmo teste ou arquivo.
    guilty, same_check = {}, {}
    for m, s in prs:
        mine = latest(pages("%s/commits/%s/check-runs" % (repo(), s)))
        both = {c: mine[c] for c in red if red[c]["conclusion"] in RED and c in mine and mine[c]["conclusion"] in RED}
        if both:
            own = read_failures(both)
            common = sorted((set(tests) & set(own[0])) | (set(client) & set(own[1])) | (set(files) & set(own[2])))
            if common:
                guilty[m] = "sozinha já reprova em " + safe(", ".join(common[:4]))
            else:
                same_check[m] = "sozinha também reprova em %s, mas só o nome do check coincide" % ", ".join(map(safe, both))
    if guilty:
        return report(prs, guilty, True)

    # 2. A única que mexe no teste que falhou ou no arquivo do erro.
    named = set(test_files(sha, tests, client) + files)
    hits = {m: sorted(named & set(touched(s, base))) for m, s in prs}
    hits = {m: h for m, h in hits.items() if h}
    if len(hits) == 1:
        m, h = next(iter(hits.items()))
        return report(prs, {m: "é a única que mexe em " + safe(", ".join(h[:4]))}, False)
    if same_check:
        return report(prs, same_check, False)
    if len(prs) == 1:
        return report(prs, {prs[0][0]: "é a única do trem"}, False)

    # 3. O CI divide: uma rodada para cada metade.
    if hits:
        say("mexem no que falhou: " + ", ".join("#%d" % m for m in hits))
    half = (len(prs) + 1) // 2
    say("o nome da falha não aponta uma só. Feche este trem e dê uma rodada de CI a cada metade; a que ficar verde já pode entrar:")
    for part in (prs[:half], prs[half:]):
        say("  bash scripts/merge-train.sh " + " ".join("%d:%s" % c for c in part))
    return 1


# ---------------------------------------------------------------- linha de comando

def pinned(text):
    got = re.fullmatch(r"([1-9]\d{0,8}):([0-9a-f]{40})", text)
    if not got:
        raise ValueError("esperava <PR>:<sha inteiro de 40 letras>, veio " + safe(text))
    return int(got.group(1)), got.group(2)


def parse(argv):
    o = {"dry": False, "refresh": True, "name": "", "mode": "", "prs": []}
    rest = list(argv)

    def take(flag):
        if not rest:
            raise ValueError(flag + " exige um valor")
        return rest.pop(0)
    while rest:
        a = rest.pop(0)
        if a == "--dry-run":
            o["dry"] = True
        elif a == "--no-refresh":
            o["refresh"] = False
        elif a == "--name":
            o["name"] = take(a)
        elif a in ("--merge", "--blame"):
            if o["mode"]:
                raise ValueError("--merge e --blame são passos separados")
            o["mode"] = a
            o["prs"].append(pinned(take(a)))
        else:
            o["prs"].append(pinned(a))
    if not o["prs"] or (o["mode"] and len(o["prs"]) != 1) or len({n for n, _ in o["prs"]}) != len(o["prs"]):
        raise ValueError("diga as PRs, sem repetir (uma só com --merge ou --blame)")
    if not o["refresh"] and (not o["dry"] or o["mode"]):
        raise ValueError("--no-refresh só vale com --dry-run: um trem de verdade precisa dos números do conjunto")
    if o["name"] and not re.fullmatch(r"[a-z0-9][a-z0-9-]{0,40}", o["name"]):
        raise ValueError("--name aceita só minúsculas, números e hífen")
    return o


def main(argv):
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(encoding="utf-8", errors="replace", newline="\n")
    try:
        o = parse(argv)
    except ValueError as e:
        print("merge-train: %s (uso: cabeçalho de scripts/merge-train.sh)" % e, file=sys.stderr)
        return 2
    try:
        if o["mode"] == "--merge":
            return merge(*o["prs"][0], o["dry"])
        if o["mode"] == "--blame":
            return blame(*o["prs"][0])
        return assemble(o["prs"], o["dry"], o["refresh"], o["name"] or datetime.datetime.now().strftime("%Y%m%d-%H%M%S"))
    except Stop as e:
        print("merge-train: %s" % e, file=sys.stderr)
        return e.code


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
