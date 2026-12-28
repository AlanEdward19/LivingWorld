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
import subprocess
import sys
import tempfile
import time

import train_numbers as numbers

ROOT = os.getcwd()
CHECKS = ("gate", "client", "integration")
BASH = shutil.which("bash") or "bash"  # no Windows, "bash" sozinho acha antes o do WSL
CONTRACT = re.compile(r"tests/contracts/(shape\.[a-z0-9-]+|openapi\.v\d+)\.json")
# Estes só crescem (o gravado junta amostras do mundo rodando): regravar do zero perderia campo, então o conflito é de gente.
SAMPLED = {"tests/contracts/shape.%s.json" % n for n in ("world-subscribe", "city-subscribe", "visual-delta")}
MEMBER = re.compile(r"^Train-(PR|Contains): (\d+) ([0-9a-f]{40})$", re.M)


class Stop(Exception):
    """Para tudo: nada foi (ou será) escrito a partir daqui."""


def safe(text, limit=200):
    """Texto de fora (nome de arquivo, de teste, chave de JSON) para o terminal e o corpo: sem controle, menção nem citação de issue."""
    text = re.sub(r"[^\w .,:;/()\[\]=+<>|\-]", "?", str(text))
    return re.sub(r"(?i)\bgh-(?=\d)", "gh ", text.replace("://", ":"))[:limit]


def say(text):
    print(text, flush=True)


# ---------------------------------------------------------------- git e gh

def run(argv, cwd=None, env=None, check=True, stdin=None):
    done = subprocess.run(argv, cwd=cwd or ROOT, env=dict(os.environ, **(env or {})), input=stdin, stdout=subprocess.PIPE,
                          stderr=subprocess.PIPE, encoding="utf-8", errors="replace")
    if check and done.returncode != 0:
        raise Stop("%s falhou (%d): %s" % (" ".join(argv[:4]), done.returncode, done.stderr.strip()[-600:]))
    return done


def git(*args, **kw):
    return run(["git", "-c", "gc.auto=0", "-c", "core.quotePath=false", "-c", "rerere.enabled=false"] + list(args), **kw)


def out(*args, **kw):
    return git(*args, **kw).stdout.strip()


def gh(path, method=None, body=None, check=True, raw=False):
    """Um pedido REST. Devolve o JSON (ou o texto, com raw); None se falhou e check=False."""
    fake = os.environ.get("LW_TRAIN_GH")  # só o teste usa: um gh falso em Python
    argv = [sys.executable, fake] if fake else ["gh"]
    argv += ["api", path] + (["-X", method] if method else []) + (["--input", "-"] if body is not None else [])
    done = run(argv, check=False, stdin=json.dumps(body) if body is not None else None)
    if raw and done.returncode != 0 and "--allow-escape-sequences" in done.stderr:  # gh recente: log com cor só sai com a opção
        done = run(argv + ["--allow-escape-sequences"], check=False)
    if done.returncode != 0:
        if check:
            raise Stop("gh api %s falhou: %s" % (path, safe(done.stderr.strip()[-300:], 300)))
        return None
    return done.stdout if raw else json.loads(done.stdout or "null")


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
        self.asked, self.main, self.refused = asked, main, []
        self.open = {p["number"]: p for p in pages(repo() + "/pulls?state=open")}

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
        fetch([p["head"]["sha"] for p in self.open.values()])
        self.own = {n: commits(p["head"]["sha"], self.main) for n, p in self.open.items()}
        while True:  # recusar uma pode deixar outra com commits de fora
            inside = {n for n, _ in good}
            bad = [(n, sha, m) for n, sha in good for m in [self.partial(n, sha, inside)] if m]
            if not bad:
                break
            for n, sha, m in bad:
                self.refuse(n, "contém parte da #%d, que tem commits de fora (ponta %s)" % (m, self.open[m]["head"]["sha"][:10]))
                good.remove((n, sha))
        ready = []
        for n, sha in good:
            if is_ancestor(sha, self.main):
                self.refuse(n, "já está inteira na main")
            else:
                ready.append((n, sha))
                state = {c: r["conclusion"] or r["status"] for c, r in latest(pages("%s/commits/%s/check-runs" % (repo(), sha))).items()}
                off = [c for c in CHECKS if state.get(c) != "success"]
                if off:
                    say("aviso: a #%d não está verde sozinha em %s; pode reprovar o trem inteiro" % (n, ", ".join(off)))
        return ready

    def partial(self, n, sha, inside):
        """A PR aberta de que `n` traz commits sem trazer a ponta; None se não há. Base comum a duas PRs, vinda de uma terceira que as
        duas trazem inteira, não conta; nem a que também está no trem, que entra completa por conta própria."""
        mine = self.own[n]
        whole = [m for m, p in self.open.items() if m != n and p["head"]["sha"] in mine]
        for m, pr in self.open.items():
            theirs = self.own[m]
            shared = mine & theirs
            if m == n or m in inside or not shared or m in whole or sha in theirs:
                continue
            if any(shared <= self.own[w] for w in whole):
                continue
            return m
        return None

    def contained(self, n):
        """As outras PRs abertas que `n` traz inteiras."""
        return [(m, p["head"]["sha"]) for m, p in sorted(self.open.items()) if m != n and p["head"]["sha"] in self.own[n]]


# ---------------------------------------------------------------- a árvore do trem

class Tree:
    """Um worktree temporário só do trem, apagado no fim (só ele: nunca `worktree prune`)."""

    def __init__(self, base):
        self.home = tempfile.mkdtemp(prefix="lw-train-")
        self.dir = os.path.join(self.home, "w")
        self.base = base
        git("worktree", "add", "-q", "--detach", self.dir, base)
        self.stale = set()  # contratos a regravar
        self.numbers = False  # números a regravar
        self.done = []  # [(PR, sha)]
        self.heads = []

    def __enter__(self):
        return self

    def __exit__(self, *_):
        for _ in range(3):
            if git("worktree", "remove", "--force", self.dir, check=False).returncode == 0:
                break
            time.sleep(2)  # um processo do dotnet pode ainda segurar a pasta no Windows
        shutil.rmtree(self.home, ignore_errors=True)
        if os.path.exists(self.dir):
            say("aviso: não consegui apagar %s; apague com `git worktree remove --force`" % self.dir)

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
        elif CONTRACT.fullmatch(path) and path not in SAMPLED and None not in (ours, theirs):
            merged = ours
            self.stale.add(path)
        else:
            return "código"
        with open(os.path.join(self.dir, path), "w", encoding="utf-8", newline="\n") as fh:
            fh.write(merged)
        self.git("add", "--", path)
        return None

    def add(self, n, sha, contains=()):
        """Junta uma PR. Devolve [] ou os conflitos [(arquivo, motivo)], com a árvore como estava antes."""
        before = (self.numbers, set(self.stale))
        old = self.head()
        message = "Trem: junta #%d\n\nTrain-PR: %d %s\n%s" % (n, n, sha, "".join("Train-Contains: %d %s\n" % c for c in contains))
        done = self.git("merge", "--no-ff", "--no-commit", sha, check=False)
        broken = [p for p in out("diff", "--name-only", "--diff-filter=U", "-z", cwd=self.dir).split("\0") if p]
        if done.returncode != 0 and not broken:
            raise Stop("git merge da #%d falhou sem conflito: %s" % (n, done.stderr.strip()[-400:]))
        bad = [(p, why) for p in broken for why in [self.resolve(p)] if why]
        if bad:
            self.git("merge", "--abort")
            self.numbers, self.stale = before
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

    def script(self, *argv, env=None):
        """Um script do repositório nesta árvore, com a saída na tela e num arquivo. Devolve (código, saída)."""
        # sem processos do dotnet segurando a pasta depois, e com os avisos do refresh em UTF-8 também no Windows
        env = dict(os.environ, MSBUILDDISABLENODEREUSE="1", UseSharedCompilation="false",
                   PYTHONIOENCODING="utf-8", **(env or {}))
        log = os.path.join(self.home, "log")
        with open(log, "wb") as fh:
            code = subprocess.run([BASH] + list(argv), cwd=self.dir, env=env, stdout=fh, stderr=subprocess.STDOUT).returncode
        with open(log, encoding="utf-8", errors="replace") as fh:
            return code, fh.read()

    def refresh(self):
        """Regrava uma vez o que o conjunto precisa e confere que só mudou o que podia. Levanta Stop se algo estourar."""
        if self.stale:
            self.refresh_contracts()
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

    def refresh_contracts(self):
        """Regrava os contratos em conflito pelos testes que os escrevem; os outros contratos ficam como as PRs os deixaram."""
        wanted = {}
        for path in sorted(self.stale):
            name = path.rsplit("/", 1)[1]
            files = out("grep", "-lF", name, "--", "tests/*.cs", cwd=self.dir, check=False).splitlines()
            for f in files:
                project = "unit" if "Tests.Unit/" in f else "integration"
                wanted.setdefault(project, set()).add("FullyQualifiedName~." + os.path.basename(f)[:-3] + ".")
            os.remove(os.path.join(self.dir, path))
        say("regravando contratos: " + ", ".join(sorted(self.stale)))
        for project, filters in wanted.items():
            code, log = self.script("scripts/test.sh", "--project", project, "--all", "--filter", "|".join(sorted(filters)),
                                    env={"LW_RECORD_CONTRACT": "1"})
            if code != 0:
                raise Stop("VERMELHO: a regravação dos contratos falhou:\n" + tail(log))
        lost = [p for p in self.stale if not os.path.exists(os.path.join(self.dir, p))]
        if lost:
            raise Stop("VERMELHO: nenhum teste regravou " + ", ".join(lost))
        others = [p for p in self.changed() if p not in self.stale]
        if others:
            self.git("checkout", "-q", "--", *others)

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
        contains = [c for c in members.contained(n)] if members else []
        bad = tree.add(n, sha, contains)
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
        body = gh("%s/pulls/%d" % (repo(), n)).get("body") or ""
        lines = "\n".join(l for l in body.splitlines() if re.search(r"clos|fix|resolv", l, re.I))
        if not lines:
            continue
        done = run([BASH, "scripts/close-issues-from-pr.sh", "--list"], env={"PR_BODY": lines})
        for issue in map(int, done.stdout.split()):
            found.setdefault(issue, []).append(n)
    real = {}
    for issue, by in sorted(found.items()):
        data = gh("%s/issues/%d" % (repo(), issue), check=False)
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


def describe(tree, inside, left, issues, rows):
    text = ["%d PRs entram juntas, com uma rodada de CI para o conjunto (#1329). Cada uma foi juntada com merge, no sha aprovado." % len(tree.done), "",
            "| PR | sha aprovado |", "|---|---|"]
    text += ["| #%d | `%s` |" % c for c in tree.done]
    extra = [c for c in inside if c not in tree.done]
    if extra:
        text += ["", "Vêm inteiras dentro delas:", ""] + ["- #%d `%s`" % c for c in extra]
    if left:
        text += ["", "Ficaram de fora:", ""] + ["- #%d: %s" % (n, re.sub(r"#(?=\d)", "PR ", why)) for n, why in left]
    text += ["", "**Issues.**"] + (["Closes #%d" % i for i in issues] if issues else ["Nenhuma das PRs fecha issue."])
    text += ["", "**Números do mundo.**"]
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
    prs = members.check()
    if not prs:
        raise Stop("nenhuma PR pode entrar no trem")
    with Tree(main) as tree:
        left = members.refused + build(tree, members, prs)
        if not tree.done:
            raise Stop("nenhuma PR sobrou no trem")
        for n, _ in tree.done:
            say("no trem #%d" % n)
        pending = []
        if refresh:
            tree.refresh()
        else:
            pending = (["números do mundo"] if tree.needs_refresh() else []) + sorted(tree.stale)
            say("regravação: " + ("faria agora: " + ", ".join(pending) if pending else "não precisa"))
        head = tree.head()
        everyone = read_members(main, head)[0]
        left = [(n, why) for n, why in left if n not in dict(everyone)]  # a que saiu pode ter vindo inteira dentro de outra
        rows = moved_numbers(tree, head)
        issues = closes(everyone)
        title = "Trem de merge: " + ", ".join("#%d" % n for n, _ in tree.done)
        body = describe(tree, everyone, left, issues, rows)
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
        pr = gh(repo() + "/pulls", "POST", {"title": title, "head": branch, "base": "main", "body": body})
        say("trem aberto: #%d %s\nquando o CI terminar: bash scripts/merge-train.sh --merge %d:%s" % (pr["number"], head, pr["number"], head))
        return 3 if left else 0


# ---------------------------------------------------------------- mesclar

def train_pr(n, sha):
    pr = gh("%s/pulls/%d" % (repo(), n))
    if pr["head"]["sha"] != sha:
        raise Stop("o trem #%d mudou de ponta: %s" % (n, pr["head"]["sha"][:10]))
    if not pr["head"]["ref"].startswith("train/") or pr["base"]["ref"] != "main" or (pr["head"]["repo"] or {}).get("full_name") != repo.name:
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
    issues = closes(everyone)
    say("trem #%d pronto: %s; fecha %s" % (n, ", ".join("#%d" % m for m, _ in everyone), ", ".join("#%d" % i for i in issues) or "nenhuma issue"))
    if dry:
        say("dry-run: não mesclei")
        return 0
    if main_tip() != main:
        raise Stop("a main andou agora mesmo: monte outro trem")
    done = gh("%s/pulls/%d/merge" % (repo(), n), "PUT", {"merge_method": "merge", "sha": sha})
    if not done.get("merged"):
        raise Stop("o GitHub não mesclou o trem")
    say("mesclado em %s" % done["sha"][:10])
    limit = time.time() + int(os.environ.get("LW_TRAIN_WAIT", "300"))  # o close-issues.yml leva cerca de um minuto
    while True:
        waiting = ["PR #%d" % m for m, _ in everyone if not gh("%s/pulls/%d" % (repo(), m))["merged"]]
        waiting += ["issue #%d" % i for i in issues if gh("%s/issues/%d" % (repo(), i))["state"] != "closed"]
        if not waiting:
            say("conferido: as PRs contidas estão mescladas e as issues fecharam")
            return 0
        if time.time() >= limit:
            raise Stop("o trem entrou na main, mas ainda está aberto: " + ", ".join(waiting))
        time.sleep(10)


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


def report(prs, guilty):
    rest = follow(prs, guilty)
    for n, why in guilty.items():
        say("CULPADA #%d: %s" % (n, why))
    dragged = [n for n, _ in prs if n not in guilty and n not in dict(rest)]
    if dragged:
        say("saem junto, porque trazem a culpada dentro: " + ", ".join("#%d" % n for n in dragged))
    if rest:
        say("podem seguir: %s\n  bash scripts/merge-train.sh %s" % (", ".join("#%d" % n for n, _ in rest), " ".join("%d:%s" % c for c in rest)))
        say("  (feche este trem antes de abrir o próximo)")
    else:
        say("podem seguir: nenhuma")
    return 0


def blame(n, sha, bisect, probe):
    repo()
    train_pr(n, sha)
    main = main_tip()
    fetch([main, sha])
    base = out("merge-base", main, sha)
    _, prs = read_members(base, sha)
    red = {name: r for name, r in latest(pages("%s/commits/%s/check-runs" % (repo(), sha))).items()
           if r["conclusion"] in ("failure", "timed_out", "cancelled")}
    if not red:
        raise Stop("nenhum check do trem está vermelho")
    say("vermelhos: " + ", ".join("%s (%s)" % (safe(k), r["conclusion"]) for k, r in sorted(red.items())))
    before = latest(pages("%s/commits/%s/check-runs" % (repo(), base)))
    for name in red:
        if name in before and before[name]["conclusion"] == "failure":
            say("aviso: a main já estava vermelha em %s antes do trem; a falha pode não ser de nenhuma PR" % safe(name))

    tests, client, files = {}, {}, []
    for r in red.values():
        got = failures(gh("%s/actions/jobs/%d/logs" % (repo(), r["id"]), check=False, raw=True) or "")
        tests.update(got[0])
        client.update(got[1])
        files += got[2]
    for name in list(tests) + list(client):
        say("falhou: " + safe(name))

    # 1. A PR que já reprova sozinha no mesmo check, no sha aprovado.
    alone = {}
    for m, s in prs:
        mine = latest(pages("%s/commits/%s/check-runs" % (repo(), s)))
        same = [c for c in red if red[c]["conclusion"] == "failure" and c in mine and mine[c]["conclusion"] == "failure"]
        if same:
            alone[m] = "já reprova sozinha em " + ", ".join(map(safe, same))
    if alone:
        return report(prs, alone)

    # 2. A única que mexe no teste que falhou ou no arquivo do erro.
    named = set(test_files(sha, tests, client) + files)
    hits = {m: sorted(named & set(touched(s, base))) for m, s in prs}
    hits = {m: h for m, h in hits.items() if h}
    if len(hits) == 1 and not bisect:
        m, h = next(iter(hits.items()))
        return report(prs, {m: "é a única que mexe em %s (pelo nome da falha; --bisect confirma)" % safe(", ".join(h[:4]))})
    if hits:
        say("mexem no que falhou: " + ", ".join("#%d" % m for m in hits))

    # 3. Dividindo o conjunto.
    steps = [[probe]] if probe else probes(tests)
    if bisect and steps:
        return split(base, prs, steps)
    if len(prs) == 1:
        return report(prs, {prs[0][0]: "é a única do trem"})
    half = (len(prs) + 1) // 2
    say("o nome da falha não aponta uma só. %s, ou dê uma rodada de CI a cada metade:"
        % ("Rode com --bisect para achar nesta máquina" if steps else "Rode com --bisect --probe <script>"))
    for part in (prs[:half], prs[half:]):
        say("  bash scripts/merge-train.sh " + " ".join("%d:%s" % c for c in part))
    return 1


def probes(tests):
    """Os comandos que repetem só os testes .NET que falharam, um por projeto."""
    projects = {}
    for name, project in tests.items():
        if project in ("Unit", "Integration", "LongRunning"):
            projects.setdefault(project.lower(), []).append("FullyQualifiedName~" + name)
    return [["scripts/test.sh", "--project", p, "--all", "--filter", "|".join(sorted(t)[:20])] for p, t in sorted(projects.items())]


def split(base, prs, steps):
    tried = {}

    def good(part):
        key = tuple(part)
        if key not in tried:
            with Tree(base) as tree:
                left = build(tree, None, part)
                if left:
                    raise Stop("a parte não junta sozinha: #%d %s" % left[0])
                if part:
                    tree.refresh()
                tried[key] = all(tree.script(*step)[0] == 0 for step in steps)
            say("parte [%s]: %s" % (", ".join("#%d" % n for n, _ in part) or "só a main", "boa" if tried[key] else "ruim"))
        return tried[key]

    if good(prs):
        raise Stop("o conjunto passa aqui: a falha não se repete nesta máquina (instável, ou só do CI). Rode o CI de novo antes de culpar alguém")
    if not good([]):
        raise Stop("a main sozinha já falha: a culpa não é de nenhuma PR")
    guilty, rest = {}, list(prs)
    while rest and not good(rest):
        low, high = 0, len(rest)  # os primeiros `low` são bons, os primeiros `high` são ruins
        while high - low > 1:
            mid = (low + high) // 2
            low, high = (mid, high) if good(rest[:mid]) else (low, mid)
        n, sha = rest[high - 1]
        single = high == 1 or not good([(n, sha)])
        guilty[n] = "falha sozinha sobre a main" if single else "só falha junto de %s" % ", ".join("#%d" % m for m, _ in rest[:low])
        rest = follow(prs, guilty)
    return report(prs, guilty)


# ---------------------------------------------------------------- linha de comando

def pinned(text):
    got = re.fullmatch(r"([1-9]\d{0,8}):([0-9a-f]{40})", text)
    if not got:
        raise ValueError("esperava <PR>:<sha inteiro de 40 letras>, veio " + safe(text))
    return int(got.group(1)), got.group(2)


def parse(argv):
    o = {"dry": False, "refresh": True, "name": "", "mode": "", "bisect": False, "probe": "", "prs": []}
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
        elif a == "--bisect":
            o["bisect"] = True
        elif a == "--probe":
            o["probe"] = os.path.abspath(take(a))
        else:
            o["prs"].append(pinned(a))
    if not o["prs"] or (o["mode"] and len(o["prs"]) != 1) or len({n for n, _ in o["prs"]}) != len(o["prs"]):
        raise ValueError("diga as PRs, sem repetir (uma só com --merge ou --blame)")
    if not o["refresh"] and (not o["dry"] or o["mode"]):
        raise ValueError("--no-refresh só vale com --dry-run: um trem de verdade precisa dos números do conjunto")
    if (o["bisect"] or o["probe"]) and o["mode"] != "--blame" or (o["probe"] and not o["bisect"]):
        raise ValueError("--bisect vale com --blame, e --probe com --bisect")
    if o["probe"] and not os.path.isfile(o["probe"]):
        raise ValueError("o script de --probe não existe")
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
            return blame(*o["prs"][0], o["bisect"], o["probe"])
        return assemble(o["prs"], o["dry"], o["refresh"], o["name"] or datetime.datetime.now().strftime("%Y%m%d-%H%M%S"))
    except Stop as e:
        print("merge-train: %s" % e, file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
