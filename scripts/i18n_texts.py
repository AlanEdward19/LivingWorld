"""Acha os textos de tela em português (#1373): cliente Godot (.gd), servidor e motor (.cs) e dados (scenarios/*.json).

Quem usa é o scripts/i18n.py. O texto em português é a chave do catálogo. Buraco de valor vira `%s` (texto) ou `%d` (número),
venha de `"... %.1f"` do GDScript, de `{acao}` das dicas de tecla ou de `$"{x}"` do C#.
"""
import glob
import json
import os
import re

LETTER = re.compile(r"[A-Za-zÀ-ÿ]")
ACCENT = re.compile(r"[À-ÿ]")
GD_SKIP = re.compile(r"client/godot/(tests|tools|lang|Scenes/dev)/|/(dev_steps|menu_steps|multiverse_steps)\.gd$")
CS_DIRS = ("LivingWorld.Domain", "LivingWorld.Simulation", "LivingWorld.Api", "LivingWorld.AI")
GD_CODE_BEFORE = re.compile(
    r"(print|printerr|push_error|push_warning|print_rich|preload|load|get_node|get_node_or_null|has_node|has_meta|set_meta|get_meta|"
    r"get_theme_\w+|add_theme_\w+|has_theme_\w+|begin_group|is_in_group|add_to_group|get_nodes_in_group|find_child|find_children|"
    r"has_method|call|call_deferred|get_environment|set_environment|get_setting|get_bus_index|get_value|set_value|get_monitor|"
    r"compile|set_shader_parameter|get_shader_parameter|set_instance_shader_parameter|tween_property|Color|matchn?|get_string_from\w+|set_deferred|"
    r"get|has|erase|begins_with|ends_with|trim_prefix|trim_suffix|get_slice|split|rsplit|find|rfind|contains|count|is_action\w*|has_feature|remove_meta|play)\(\s*$")
PLACE_GD = re.compile(r"%%|%[-+0]*\d*(?:\.\d+|\.\*)?([sdfcxX])|\{[a-z_]+\}")


# A recusa do motor: `$"{PlayerCommands.Conflict} go: o corpo está ocupado"`. A tela tira o tipo e o nome do pedido e mostra só o resto.
REFUSAL = re.compile(r"(?:\w+\.)*(?:Conflict|NotFound|Refused|Forbidden|Invalid)")
# As falas por regras são coladas umas nas outras: além do texto inteiro, cada frase dele precisa de tradução.
SPOKEN = re.compile(r"/(RuleBasedLlmProvider|EngagementText)\.cs$")
ORDER = re.compile(r"^(?:(?:%s|[A-Za-z_]+): )+")


def slashes(text):
    text = re.sub(r"(?<!\\)\\u([0-9a-fA-F]{4})", lambda m: chr(int(m.group(1), 16)), text)
    return text.replace("\\n", "\n").replace("\\t", "\t").replace('\\"', '"').replace("\\'", "'").replace("\\\\", "\\")


def gd_strings(source):
    """(linha, texto, antes, depois) de cada literal do GDScript; `&"nome"` e `^"no"` ficam de fora."""
    found, i, size, line = [], 0, len(source), 1
    while i < size:
        char = source[i]
        if char == "#":
            i = source.find("\n", i)
            if i < 0:
                break
        elif char == "\n":
            line += 1
            i += 1
        elif char in "\"'":
            quote = source[i:i + 3] if source[i:i + 3] in ('"""', "'''") else char
            end = i + len(quote)
            while end < size and not source.startswith(quote, end):
                end += 2 if source[end] == "\\" else 1
            raw = source[i + len(quote):end]
            if i == 0 or source[i - 1] not in "&^$%":
                found.append((line, slashes(raw), source[max(0, i - 90):i], source[end + len(quote):end + len(quote) + 40]))
            line += raw.count("\n")
            i = end + len(quote)
        else:
            i += 1
    return found


def cs_strings(source):
    """(linha, texto, antes, depois) de cada literal do C#; `{expr}` da interpolada vira `%s` e a expressão também é lida."""
    found, i, size = [], 0, len(source)

    def line_at(pos):
        return source.count("\n", 0, pos) + 1

    def hole(pos, width):
        """Do `{` em pos: devolve (fim, literais de dentro)."""
        depth, j, inner = 0, pos + width, []
        while j < size:
            if source[j] in "({[":
                depth += 1
            elif source[j] in ")]":
                depth -= 1
            elif source[j] == "}":
                if depth == 0:
                    return j + width, inner
                depth -= 1
            elif source[j] == "'" and j + 2 < size and (source[j + 2] == "'" or source[j + 1] == "\\"):
                j = source.index("'", j + 2)
            elif source[j] == '"' or source[j:j + 2] in ('$"', '@"'):
                j, more = read(j)
                inner += more
                continue
            j += 1
        return size, inner

    def read(pos):
        """Um literal em pos: (fim, [achados])."""
        start, dollars, verbatim = pos, 0, False
        while source[pos] in "$@":
            dollars += source[pos] == "$"
            verbatim |= source[pos] == "@"
            pos += 1
        quotes = 0
        while pos + quotes < size and source[pos + quotes] == '"':
            quotes += 1
        raw = quotes >= 3
        if quotes == 2 and not raw:
            return pos + 2, []
        closing = '"' * quotes if raw else '"'
        j, parts, inner, refusal = pos + len(closing), [], [], False
        while j < size:
            if raw and source.startswith(closing, j):
                break
            if not raw and source[j] == '"':
                if verbatim and source[j:j + 2] == '""':
                    parts.append('"')
                    j += 2
                    continue
                break
            if not raw and not verbatim and source[j] == "\\":
                if source[j + 1] == "u":
                    parts.append(chr(int(source[j + 2:j + 6], 16)))
                    j += 6
                    continue
                parts.append(slashes(source[j:j + 2]))
                j += 2
                continue
            if dollars and source[j] == "{":
                if not raw and source[j:j + 2] == "{{":
                    parts.append("{")
                    j += 2
                    continue
                opened = j
                j, more = hole(j, dollars if raw else 1)
                refusal |= not parts and REFUSAL.fullmatch(source[opened:j].strip("{}")) is not None
                inner += more
                parts.append("%s")
                continue
            if dollars and source[j:j + 2] == "}}":
                parts.append("}")
                j += 2
                continue
            parts.append(source[j])
            j += 1
        text = "".join(parts)
        if raw and "\n" in text:
            lines = text.split("\n")[1:]
            margin = len(lines[-1]) - len(lines[-1].lstrip()) if lines else 0
            text = "\n".join(part[margin:] for part in lines[:-1])
        end = j + len(closing)
        shown = [text] + ([ORDER.sub("", text.removeprefix("%s ").lstrip())] if refusal and text.startswith("%s ") else [])
        return end, [(line_at(start), said, source[max(0, start - 120):start], source[end:end + 40]) for said in shown if said] + inner

    while i < size:
        two = source[i:i + 2]
        if two == "//":
            i = source.find("\n", i)
            if i < 0:
                break
        elif two == "/*":
            i = source.index("*/", i) + 2
        elif source[i] == "'":
            i = source.index("'", i + (2 if source[i + 1] != "\\" else 3)) + 1
        elif source[i] == '"' or re.match(r'[$@]+"', source[i:i + 6]):
            i, more = read(i)
            found += more
        else:
            i += 1
    return found


def template(text):
    """A forma da chave: os buracos do GDScript viram `%s` ou `%d`."""
    def one(match):
        if match.group(0) == "%%":
            return "%%"
        kind = match.group(1)
        return "%d" if kind in ("d", "f") else "%s"
    return PLACE_GD.sub(one, text)


def keys(text):
    """As chaves do catálogo para este texto: `{quem}` dos dados e do C# também é buraco, e `{preso|presa}` são duas frases."""
    text = re.sub(r"\{[\w.-]+\}", "%s", text)
    pair = re.search(r"\{([\wÀ-ÿ -]*)\|([\wÀ-ÿ -]*)\}", text)
    if pair is None:
        return [text]
    return [one for said in pair.groups() for one in keys(text[:pair.start()] + said + text[pair.end():])]


def looks_text(text):
    """Parece frase ou nome de tela, e não um id do código?"""
    if re.search(r"shader_type|render_mode|\buniform \w+ |\bvarying |void vertex|textureLod|\bvec[234]\b", text):
        return False
    bare = re.sub(r"%[sd]", "", text)
    if not LETTER.search(bare) or re.match(r"(res|user|https?|ws)://|/|#", text):
        return False
    if ACCENT.search(bare):
        return True
    if re.search(r"[{}<=]|;\s*(\n|$)|\b(uniform|void|vec3)\b|^[A-Z][a-z]+[A-Z]\w*$|^[\w-]+[.:_/][\w.:/-]+$|^\w+\($", bare):
        return False
    return bool(re.search(r"[A-Za-z]{2,}[ ,.!?…:]+.*[A-Za-z]|^[A-Z][a-z]+|^[A-Z] [a-z]+", bare.strip()) or (re.search(r"%[sd]", text) and re.search(r"[a-z]{2}", bare)))


def client_texts(root="."):
    for path in sorted(glob.glob(os.path.join(root, "client/godot/**/*.gd"), recursive=True)):
        path = path.replace(os.sep, "/")
        if GD_SKIP.search(path):
            continue
        for line, text, before, after in gd_strings(open(path, encoding="utf-8").read()):
            if GD_CODE_BEFORE.search(before) or re.search(r"(?<!tab)\.name\s*=\s*$", before):
                continue
            yield path, line, template(text), before, after


def server_texts(root="."):
    for folder in CS_DIRS:
        for path in sorted(glob.glob(os.path.join(root, "src", folder, "**/*.cs"), recursive=True)):
            path = path.replace(os.sep, "/")
            if re.search(r"/(obj|bin|Migrations)/", path):
                continue
            for line, text, before, after in cs_strings(open(path, encoding="utf-8-sig").read()):
                yield path, line, text, before, after
                if SPOKEN.search(path) and len(parts := re.findall(r"\S.*?[.!?](?= |$)", text)) > 1:
                    yield from ((path, line, part, before, after) for part in parts)


def data_texts(root="."):
    def walk(node, trail):
        if isinstance(node, dict):
            for key, value in node.items():
                yield from walk(value, trail + [key])
        elif isinstance(node, list):
            for value in node:
                yield from walk(value, trail)
        elif isinstance(node, str):
            yield ".".join(trail), node
    for path in sorted(glob.glob(os.path.join(root, "scenarios/**/*.json"), recursive=True)):
        if os.path.basename(path) == "press.json":  # #1566: cada texto do jornal já traz pt e en
            continue
        path = path.replace(os.sep, "/")
        for trail, text in walk(json.load(open(path, encoding="utf-8")), []):
            yield path, trail, text


# Do servidor e do motor, o que nunca chega à tela de quem joga: exceção, log, validação de quem escreve cenário, prompt da IA.
CS_CODE_BEFORE = re.compile(
    r"(Exception|Obsolete|Log(?:Warning|Information|Error|Debug|Critical)|WriteLine|ThrowIf\w*|SqlRaw\w*|Regex|TryGetProperty|GetProperty|"
    r"HasAny|GetSection|MapGet|MapPost|HasColumnName|ToTable|Fork|Stream)\([^;]*$")
CS_FILE_SKIP = re.compile(r"/WorldPack\.cs$|/Llm/(?!HeardFactText|FallbackResponder|SpeechLanguage)|LivingWorld\.AI/(?!RuleBased)|Loader\w*(\.\w+)?\.cs$|Validation\w*\.cs$|ScenarioJson\.cs$|WorldSnapshot|RuleReader|/Snapshot/|/Serialization/|"
                          r"DefaultPeriodSeeder\.(?!cs)|ScenarioRunner|Report\.cs$")
CS_ID = re.compile(r"^[\w%-]+[-|:/][\w%|:/-]*$|^[A-Z]\w*$|^%s\.\w+$|\b(SELECT|INSERT|CREATE|UPDATE|PRAGMA)\b")


def visible_server(path, text, before):
    if re.search(r'\["(Name|NameFemale|Description)"\] = \$?$', before):
        return True
    if CS_FILE_SKIP.search(path) or CS_CODE_BEFORE.search(before.split(";")[-1]):
        return False
    if "/LivingWorld.Api/" not in path and re.match(r"^(%s|[A-Z])[\w%]*[.\[][^ ]*: |^[A-Z]\w+: [a-z]", text):
        return False
    if "/Visual/Catalogs/" in path and re.search(r"=>\s*$|\?\s*$", before) and re.match(r"[A-ZÀ-Ý]", text):
        return True
    return not (CS_ID.search(text) and not ACCENT.search(text))


# Dos cenários, o que é id, cor, palavra de busca, nome de gente, valor fechado do motor ou nota de quem escreveu o arquivo.
DATA_SKIP = re.compile(
    r"(^|\.)(id|Id|colors?|Color|Shape|shape|Effects|effects|Member|Find|kind|Kind|Mode|icon|on|format|version|anchor|Sex|Preset|Stage|Gas|Goal|Authority|careDuring|"
    r"Lineage|DaughterCity|Emotion|Action|Company|Place|State|actions|action|life|Hosts|Setting|Rock|Route|Reliability|Sidewalk|Street|DefaultAction|StartHour|rare|requires|replaces|"
    r"Landlord|Tenant)$|Members\.Name$|(^|\.)_|^FurnishingsLeftOut|^texts\.")


def visible_data(trail, text):
    if not LETTER.search(text) or (DATA_SKIP.search(trail) and trail != "Multiverse.Incursions.Causes.Goal"):
        return False
    return not re.fullmatch(r"[a-z0-9_.:|/#-]+\??|[A-Z][A-Za-z]+[A-Z][A-Za-z]*", text) or ACCENT.search(text) is not None
