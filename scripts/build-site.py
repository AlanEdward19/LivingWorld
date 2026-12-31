#!/usr/bin/env python3
"""Gera o site do projeto (GitHub Pages) de site/ e docs/media/. Só biblioteca padrão. Use por `bash scripts/site.sh`.

Cada página é site/content/<idioma>/<slug>.md (ou .html), com cabeçalho `chave: valor` até a linha `---`.
Links: page:<slug>[#seção] (outra página), repo:<caminho> (arquivo no GitHub), media:<arquivo> (docs/media, ou o caminho em "media" de site.json).
Sai 1 com link quebrado, imagem que não existe, página sem par no outro idioma ou cabeçalho incompleto."""
import argparse, html, json, re, shutil, sys, unicodedata
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SITE = ROOT / "site"
REPO = "https://github.com/AlanEdward19/LivingWorld"
BASE = "https://alanedward19.github.io/LivingWorld/"
CFG = json.loads((SITE / "site.json").read_text(encoding="utf-8"))
LANGS = list(CFG["langs"])
errors = []


def media_file(name):
    return ROOT / CFG["media"].get(name, f"docs/media/{name}")


def webp_size(name):
    """`width` e `height` de um WebP, para o texto não pular ao carregar a imagem. "" se não der para ler."""
    path = media_file(name)
    head = path.read_bytes()[:30] if path.is_file() else b""
    if head[12:16] == b"VP8X":
        w, h = (int.from_bytes(head[i:i + 3], "little") + 1 for i in (24, 27))
    elif head[12:16] == b"VP8 ":
        w, h = (int.from_bytes(head[i:i + 2], "little") & 0x3FFF for i in (26, 28))
    elif head[12:16] == b"VP8L":
        bits = int.from_bytes(head[21:25], "little")
        w, h = (bits & 0x3FFF) + 1, (bits >> 14 & 0x3FFF) + 1
    else:
        return ""
    return f' width="{w}" height="{h}"'


def slugify(text):
    text = unicodedata.normalize("NFKD", re.sub(r"<[^>]+>|[`*]", "", text)).encode("ascii", "ignore").decode()
    return re.sub(r"[^a-z0-9]+", "-", text.lower()).strip("-")


def inline(text):
    codes = []
    def keep(m):
        codes.append(f"<code>{html.escape(m[1], quote=False)}</code>")
        return f"\0{len(codes) - 1}\0"
    text = html.escape(re.sub(r"`([^`]+)`", keep, text), quote=False)
    text = re.sub(r"\[([^\]]+)\]\(([^)\s]+)\)", lambda m: f'<a href="{html.escape(m[2])}">{m[1]}</a>', text)
    text = re.sub(r"\*\*(.+?)\*\*", r"<strong>\1</strong>", text)
    return re.sub("\0(\\d+)\0", lambda m: codes[int(m[1])], text)


def markdown(src):
    """O pedaço de Markdown que as páginas usam: ## ###, parágrafo, listas, tabela, bloco de código, figura."""
    out, lines, i = [], src.splitlines(), 0
    special = re.compile(r"(#{2,3} |```|\||- |\d+\. |!\[)")
    while i < len(lines):
        line = lines[i]
        if not line.strip():
            i += 1
        elif m := re.match(r"(#{2,3}) (.+)", line):
            n = len(m[1])
            out.append(f'<h{n} id="{slugify(m[2])}">{inline(m[2])}</h{n}>')
            i += 1
        elif line.startswith("```"):
            end = next((j for j in range(i + 1, len(lines)) if lines[j].startswith("```")), len(lines))
            out.append(f'<pre tabindex="0"><code>{html.escape(chr(10).join(lines[i + 1:end]), quote=False)}</code></pre>')
            i = end + 1
        elif m := re.match(r'!\[([^\]]*)\]\((\S+) "([^"]+)"\)', line):
            out.append(f'<figure><img src="{m[2]}" alt="{html.escape(m[1])}"{webp_size(m[2].removeprefix("media:"))} loading="lazy"><figcaption>{inline(m[3])}</figcaption></figure>')
            i += 1
        elif line.startswith("|"):
            rows = []
            while i < len(lines) and lines[i].startswith("|"):
                rows.append([c.strip() for c in lines[i].strip().strip("|").split("|")])
                i += 1
            head = "".join(f'<th scope="col">{inline(c)}</th>' for c in rows[0])
            body = "".join("<tr>" + "".join(f"<td>{inline(c)}</td>" for c in r) + "</tr>" for r in rows[2:])
            out.append(f'<div class="scroll" tabindex="0"><table><thead><tr>{head}</tr></thead><tbody>{body}</tbody></table></div>')
        elif m := re.match(r"(- |\d+\. )", line):
            tag, mark = ("ul", r"- ") if m[1] == "- " else ("ol", r"\d+\. ")
            items = []
            while i < len(lines) and re.match(mark, lines[i]):
                items.append(f"<li>{inline(re.sub('^' + mark, '', lines[i]))}</li>")
                i += 1
            out.append(f"<{tag}>{''.join(items)}</{tag}>")
        else:
            para = []
            while i < len(lines) and lines[i].strip() and not (para and special.match(lines[i])):
                para.append(lines[i].strip())
                i += 1
            out.append(f"<p>{inline(' '.join(para))}</p>")
    return "\n".join(out)


def load():
    pages = {}
    for lang in LANGS:
        folder = SITE / "content" / lang
        for f in sorted([*folder.rglob("*.md"), *folder.rglob("*.html")]):
            slug = f.relative_to(folder).with_suffix("").as_posix()
            head, sep, body = f.read_text(encoding="utf-8").partition("\n---\n")
            meta = dict(l.split(": ", 1) for l in head.splitlines() if ": " in l)
            for key in ("title", "nav", "desc"):
                if not sep or key not in meta:
                    errors.append(f"{lang}/{slug}: falta '{key}' no cabeçalho")
                    meta.setdefault(key, slug)
            pages[lang, slug] = {**meta, "home": f.suffix == ".html", "body": markdown(body) if f.suffix == ".md" else body}
    slugs = {lang: {s for l, s in pages if l == lang} for lang in LANGS}
    for lang in LANGS:
        for s in sorted(set().union(*slugs.values()) - slugs[lang]):
            errors.append(f"{lang}/{s}: a página existe em outro idioma e falta neste")
    for s in sorted(set().union(*slugs.values()) - {"index", *CFG["order"]}):
        errors.append(f"{s}: fora de 'order' em site.json, ninguém chega nela")
    return pages


def path_of(lang, slug):
    parts = ([] if lang == LANGS[0] else [lang]) + ([] if slug == "index" else slug.removesuffix("/index").split("/"))
    return "".join(p + "/" for p in parts)


def resolve(text, pages, lang, slug, up):
    def link(m):
        attr, kind, target = m[1], m[2], m[3]
        if kind == "media":
            if not media_file(target).is_file():
                errors.append(f"{lang}/{slug}: imagem não existe: {target}")
            return f'{attr}="{up}media/{target}"'
        if kind == "repo":
            if not (ROOT / target).exists():
                errors.append(f"{lang}/{slug}: arquivo não existe no repositório: {target}")
            return f'{attr}="{REPO}/{"tree" if (ROOT / target).is_dir() else "blob"}/main/{target}"'
        name, _, anchor = target.partition("#")
        page = pages.get((lang, name))
        if not page:
            errors.append(f"{lang}/{slug}: página não existe: {name}")
        elif anchor and f'id="{anchor}"' not in page["body"]:
            errors.append(f"{lang}/{slug}: seção não existe: {target}")
        return f'{attr}="{up}{path_of(lang, name) or ("./" if not up else "")}{"#" + anchor if anchor else ""}"'
    return re.sub(r'(href|src|srcset)="(page|repo|media):([^"]*)"', link, text)


def game_data(page, t, url):
    """Os dados estruturados da página inicial: a busca entende que isto é um jogo, para quais sistemas e quanto custa."""
    data = {"@context": "https://schema.org", "@type": "VideoGame", "name": "Living World", "description": page["desc"], "url": url,
            "image": BASE + "og.jpg", "genre": ["Simulation", "Sandbox"], "gamePlatform": ["Windows", "Linux", "macOS"],
            "operatingSystem": "Windows, Linux, macOS", "applicationCategory": "GameApplication", "inLanguage": "pt-BR",
            "downloadUrl": f"{REPO}/releases/latest", "offers": {"@type": "Offer", "price": "0", "priceCurrency": "USD"},
            "author": {"@type": "Person", "name": t["license"].split("2026 ")[1].split(".")[0]}}
    return '<script type="application/ld+json">' + json.dumps(data, ensure_ascii=False).replace("<", "\\u003c") + "</script>"


def render(pages, lang, slug, template):
    page, t = pages[lang, slug], CFG["langs"][lang]
    here = path_of(lang, slug)
    up = "../" * here.count("/")
    order = CFG["order"]
    def a(s, cls=""):
        now = ' aria-current="page"' if s == slug else ""
        return f'<a href="page:{s}"{now}{cls}>{html.escape(pages[lang, s]["nav"])}</a>'
    main = page["body"]
    if not page["home"]:
        k = order.index(slug) if slug in order else -1
        near = [f'<a rel="{rel}" href="page:{order[j]}"><small>{t[rel]}</small>{html.escape(pages[lang, order[j]]["title"])}</a>'
                for rel, j in (("prev", k - 1), ("next", k + 1)) if k >= 0 and 0 <= j < len(order) and (lang, order[j]) in pages]
        side = "".join(f"<h2>{t[g]}</h2>" + "".join(a(s) for s in order if s.startswith("wiki/") == (g == "wiki") and (lang, s) in pages)
                       for g in ("guide", "wiki"))
        toc = re.findall(r'<h2 id="([^"]+)">(.*?)</h2>', main)
        jump = f'<nav class="jump" aria-label="{t["on_page"]}"><h2>{t["on_page"]}</h2>' + "".join(f'<a href="#{i}">{re.sub("<[^>]+>", "", x)}</a>' for i, x in toc) + "</nav>" if len(toc) > 2 else ""
        main = (f'<div class="doc"><nav class="side" aria-label="{t["sections"]}">{side}</nav><article><h1>{html.escape(page["title"])}</h1>'
                f'<p class="lead">{html.escape(page["desc"])}</p>{main}<nav class="near" aria-label="{t["continue"]}">{"".join(near)}</nav></article>{jump}</div>')
    other = "".join(f'<a href="{up}{path_of(l, slug) or "./"}" hreflang="{CFG["langs"][l]["code"]}" lang="{CFG["langs"][l]["code"]}">{CFG["langs"][l]["name"]}</a>'
                    for l in LANGS if l != lang)
    alt = "".join(f'<link rel="alternate" hreflang="{CFG["langs"][l]["code"]}" href="{BASE}{path_of(l, slug)}">' for l in LANGS)
    values = {
        "lang": t["code"], "title": html.escape(page["title"] if page["home"] else f'{page["title"]} · Living World'),
        "desc": html.escape(page["desc"]), "url": BASE + here, "base": BASE, "alt": alt, "up": up, "repo": REPO, "other": other,
        "body_class": "home" if page["home"] else "docs", "home": f"{up}{path_of(lang, 'index')}" or "./",
        "menu": "".join(a(s) for s in CFG["menu"] if (lang, s) in pages), "main": main,
        "data": game_data(page, t, BASE + here) if page["home"] else "",
        **{k: t[k] for k in ("locale", "og_alt", "skip", "foot", "license", "source", "issues", "language")},
    }
    out = re.sub(r"\{\{(\w+)\}\}", lambda m: values[m[1]], template)
    return resolve(out, pages, lang, slug, up)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", type=Path, default=ROOT / "artifacts/site")
    out = ap.parse_args().out
    pages, template = load(), (SITE / "template.html").read_text(encoding="utf-8")
    made = {(l, s): render(pages, l, s, template) for l, s in pages}
    if errors:
        print("\n".join(f"site: {e}" for e in errors), file=sys.stderr)
        return 1
    if out.exists():
        shutil.rmtree(out)
    shutil.copytree(SITE / "static", out)
    (out / "media").mkdir()
    used = {m for text in made.values() for m in re.findall(r'(?:src|srcset|href)="[./]*media/([^"]+)"', text)}
    for name in used:
        shutil.copy2(media_file(name), out / "media" / name)
    for (lang, slug), text in made.items():
        target = out / path_of(lang, slug) / "index.html"
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(text.encode("utf-8"))
    urls = "".join(f"<url><loc>{BASE}{path_of(l, s)}</loc></url>" for l, s in sorted(pages))
    (out / "sitemap.xml").write_text(f'<?xml version="1.0" encoding="UTF-8"?><urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">{urls}</urlset>', encoding="utf-8")
    print(f"site: OK, {len(made)} páginas em {out}")
    return 0


if __name__ == "__main__":
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(encoding="utf-8")
    sys.exit(main())
