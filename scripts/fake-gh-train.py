# -*- coding: utf-8 -*-
"""O `gh api` falso de test-merge-train.sh (#1329): responde como o GitHub a partir de arquivos em $LW_FAKE e do origin local.

prs/<n> é o corpo da PR (ramo pr<n>, ou prs/<n>.ref); .draft, .base, .state e .fork mudam o resto. issues/<n>: open ou closed. checks/<sha>/<nome>:
a conclusão; logs/<sha>/<nome>: o log. broken: regex dos pedidos que dão 502 (broken-after: só depois do merge); race: a main anda
junto com o merge; lost: o merge acontece e a resposta se perde;
cut: a resposta do merge vem cortada, sem merge. Todo pedido que escreve vai para `writes`. O merge é um merge de verdade no origin.
"""
import json
import os
import re
import subprocess
import sys

F = os.environ["LW_FAKE"]
O = os.path.join(F, "origin.git")


def git(*args):
    return subprocess.run(["git", "-C", O] + list(args), stdout=subprocess.PIPE, encoding="utf-8").stdout.strip()


def read(path, default=None):
    try:
        with open(os.path.join(F, path), encoding="utf-8") as fh:
            return fh.read()
    except OSError:
        return default


def write(path, text, mode="w"):
    os.makedirs(os.path.dirname(os.path.join(F, path)), exist_ok=True)
    with open(os.path.join(F, path), mode, encoding="utf-8", newline="\n") as fh:
        fh.write(text)


def pull(n):
    ref = read("prs/%s.ref" % n, "pr%s" % n)
    return {"number": int(n), "body": read("prs/" + n), "draft": read("prs/%s.draft" % n) is not None, "merged": read("prs/%s.merged" % n) is not None,
            "state": read("prs/%s.state" % n, "open"), "base": {"ref": read("prs/%s.base" % n, "main")},
            "head": {"ref": ref, "sha": read("prs/%s.sha" % n) or git("rev-parse", "refs/heads/" + ref), "repo": {"full_name": read("prs/%s.fork" % n, "dono/repo")}},
            "merge_commit_sha": read("prs/%s.merged" % n)}


def numbers():
    return sorted((f for f in os.listdir(os.path.join(F, "prs")) if f.isdigit()), key=int)


def checks():
    """[(id, sha, nome)] numa ordem estável."""
    top = os.path.join(F, "checks")
    found = [(s, c) for s in sorted(os.listdir(top)) for c in sorted(os.listdir(os.path.join(top, s)))] if os.path.isdir(top) else []
    return [(i + 1, s, c) for i, (s, c) in enumerate(found)]


def merge(n, sent):
    pr = pull(n)
    assert sent == {"merge_method": "merge", "sha": pr["head"]["sha"]}, sent
    if read("race") is not None:
        old = git("rev-parse", "main")
        git("update-ref", "refs/heads/main", git("commit-tree", "main^{tree}", "-p", old, "-m", "de outra pessoa"))
    main = git("rev-parse", "main")
    tree = git("merge-tree", "--write-tree", main, sent["sha"])
    new = git("commit-tree", tree, "-p", main, "-p", sent["sha"], "-m", "Merge pull request #" + n)
    git("update-ref", "refs/heads/main", new)
    for m in numbers():
        got = pull(m)
        if got["state"] == "open" and got["base"]["ref"] == "main" and subprocess.run(["git", "-C", O, "merge-base", "--is-ancestor", got["head"]["sha"], new]).returncode == 0:
            write("prs/%s.merged" % m, new)
            write("prs/%s.state" % m, "closed")
            for i in re.findall(r"(?:Closes|Fixes) #(\d+)", got["body"] or ""):
                if read("noclose") is None:
                    write("issues/" + i, "closed")
    return {"merged": True, "sha": new}


def answer(path, method, sent):
    path = path.replace("repos/dono/repo/", "")
    if path.startswith("pulls?state=open"):
        return [p for p in map(pull, numbers()) if p["state"] == "open"]
    got = re.fullmatch(r"pulls/(\d+)", path)
    if got:
        return pull(got.group(1))
    got = re.fullmatch(r"issues/(\d+)", path)
    if got:
        state = read("issues/" + got.group(1))
        return {"state": state} if state else None
    got = re.match(r"commits/(\w+)/check-runs", path)
    if got:
        runs = [(i, c, read("checks/%s/%s" % (s, c))) for i, s, c in checks() if s == got.group(1)]
        return {"check_runs": [{"id": i, "name": c, "app": {"slug": "github-actions"}, "status": v if v == "in_progress" else "completed",
                                "conclusion": None if v == "in_progress" else v} for i, c, v in runs]}
    if path == "pulls" and method == "POST":
        n = str(max([99] + [int(x) for x in numbers()]) + 1)
        write("prs/%s.ref" % n, sent["head"])
        write("prs/" + n, sent["body"])
        return {"number": int(n)}
    got = re.fullmatch(r"pulls/(\d+)/merge", path)
    if got and method == "PUT":
        return merge(got.group(1), sent)
    return None


def main(argv):
    sys.stdout.reconfigure(encoding="utf-8", newline="\n")
    path = re.sub(r"(?i)^repos/dono/repo\b", "repos/dono/repo", argv[1])
    method = argv[argv.index("-X") + 1] if "-X" in argv else "GET"
    sent = json.loads(sys.stdin.buffer.read().decode("utf-8")) if "--input" in argv else None
    if method != "GET":
        write("writes", "%s %s\n" % (method, path), "a")
    asked = "%s %s" % (method, path)
    for name in ["broken"] + (["broken-after"] if "/merge" in read("writes", "") else []):
        if read(name) and re.search(read(name), asked):
            print("gh: Bad Gateway (HTTP 502)", file=sys.stderr)
            return 1
    if method == "PUT" and read("cut") is not None:
        print('{"merged": tr')
        return 0
    log = re.fullmatch(r"repos/dono/repo/actions/jobs/(\d+)/logs", path)
    if log:
        sha, name = {i: (s, c) for i, s, c in checks()}[int(log.group(1))]
        print(read("logs/%s/%s" % (sha, name), ""))
        return 0
    got = answer(path, method, sent)
    if got is None:
        print("gh: Not Found (HTTP 404)", file=sys.stderr)
        return 1
    if method == "PUT" and read("lost") is not None:
        print("gh: Gateway Timeout (HTTP 504)", file=sys.stderr)
        return 1
    print(json.dumps(got))
    return 0


sys.exit(main(sys.argv[1:]))
