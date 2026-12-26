#!/usr/bin/env python3
"""Maior parada do mundo aberto numa colisão de universos (#691, #1056), vista de fora, contra uma API já no ar.

O relógio é lido em `/simulation/status` por uma thread; parada é o tempo entre dois avanços dele. Três regras, cada uma de uma medida que saiu errada:
- a parada que ainda corre quando a medida acaba conta também;
- a colisão só acaba quando o relógio volta a andar depois do fim dela;
- resposta de erro do status não mata a medida calada: ela segue, conta como falha e reprova.

Uso: incursion-pauses.py <porta> <token> [--people N] [--limit MS]      (medida; sai 1 se passar do limite)
     incursion-pauses.py <porta> <token> --people N --plain DIAS        (a referência: a vida comum de N pessoas)
     incursion-pauses.py selftest                                       (as três regras, sem API)
"""
import argparse, json, sys, threading, time, urllib.error, urllib.request
from pathlib import Path

HOUR = 3_600_000
DAY = 24 * HOUR


class Pauses:
    """Os intervalos entre avanços do relógio. Função só do que lhe contam: hora do mundo e instante real."""

    def __init__(self, at, now):
        self.at, self.since, self.gaps, self.failures = at, now, [], []

    def saw(self, at, now):
        if at != self.at:
            self.gaps.append(now - self.since)
            self.at, self.since = at, now

    def close(self, now):
        """Fim da medida: a parada em curso vale pelo que já durou."""
        self.gaps.append(now - self.since)
        self.since = now

    @property
    def longest(self):
        return max(self.gaps, default=0.0)

    @property
    def median(self):
        gaps = sorted(self.gaps)
        return gaps[len(gaps) // 2] if gaps else 0.0


def watch(read, over, now=time.time, sleep=time.sleep, limit=300.0, after=1):
    """Lê o relógio até `over()` e mais `after` dele (as levas de quem fugiu chegam depois do fim), ou até `limit` segundos."""
    start = now()
    pauses, early, ended_at = None, [], None
    while now() - start < limit:
        try:
            at = read()
            if pauses is None:
                pauses = Pauses(at, now())
                pauses.failures += early
            pauses.saw(at, now())
            if ended_at is not None and at >= ended_at + after:
                return pauses
            if ended_at is None and over():
                ended_at = at
        except Exception as error:  # noqa: BLE001 - qualquer falha da leitura é achado, nunca o fim da medida
            (early if pauses is None else pauses.failures).append(str(error))
        sleep(0.001)
    if pauses is None:
        raise RuntimeError(f"o status nunca respondeu: {early[-1] if early else 'sem leitura'}")
    pauses.close(now())
    return pauses


def selftest():
    def run(script, end, limit=100.0):
        """`script`: (instante, hora do mundo ou exceção), em ordem; o relógio falso anda 0,1 s por leitura."""
        clock = [0.0]

        def read():
            value = [v for t, v in script if t <= clock[0] + 1e-9][-1]
            if isinstance(value, Exception):
                raise value
            return value

        def sleep(_):
            clock[0] += 0.1

        return watch(read, lambda: clock[0] >= end, lambda: clock[0], sleep, limit)

    fails = 0

    def ok(name, got, want):
        nonlocal fails
        fails += got != want
        print(f"ok   - {name}" if got == want else f"FAIL - {name}: esperado {want}, veio {got}")

    ok("relógio que anda não tem parada longa", round(run([(t / 10, t) for t in range(30)], end=1).longest, 1), 0.1)
    ok("a parada que só acaba depois do fim da colisão conta inteira", round(run([(0, 1), (0.5, 2), (60, 3)], end=2).longest), 60)
    ok("a parada que nunca acaba conta até o fim da medida", round(run([(0, 1), (0.5, 2)], end=2, limit=30.0).longest), 30)
    broken = run([(0, 1), (0.5, 2), (1, RuntimeError("500")), (40, 3), (41, 4)], end=2)
    ok("erro do status não esconde a parada", round(broken.longest), 40)
    ok("e fica contado", len(broken.failures) > 0, True)
    ok("erro já na primeira leitura também fica contado", len(run([(0, RuntimeError("500")), (1, 1), (2, 2), (4, 3)], end=3).failures) > 0, True)
    print("incursion-pauses: OK" if fails == 0 else f"incursion-pauses: {fails} falha(s)")
    return fails


def measure(port, token, people, limit_ms, plain=0):
    def call(method, path, body=None):
        data = None if body is None else json.dumps(body).encode("utf-8")
        request = urllib.request.Request(f"http://localhost:{port}{path}", method=method, data=data,
                                         headers={"Content-Type": "application/json", "X-Admin-Token": token})
        try:
            with urllib.request.urlopen(request, timeout=900) as answer:
                return json.loads(answer.read() or b"null")
        except urllib.error.HTTPError as error:
            raise RuntimeError(f"{method} {path}: {error.code} {error.read().decode('utf-8', 'replace')[:200]}") from None

    def clock():
        return call("GET", "/simulation/status")["atMs"]

    def patient(method, path, body=None):
        """Pede de novo enquanto o multiverso está ocupado (409)."""
        until = time.time() + 120
        while True:
            try:
                return call(method, path, body)
            except RuntimeError as error:
                if ": 409" not in str(error) or time.time() > until:
                    raise
                time.sleep(0.1)

    def live(days):
        call("POST", "/simulation/speed", {"ticksPerSecond": 1000})
        call("POST", "/simulation/resume")
        end = clock() + days * DAY
        while clock() < end:
            time.sleep(0.02)
        call("POST", "/simulation/pause")

    scenario = json.loads((Path(__file__).resolve().parent.parent / "scenarios/periods/medieval.json").read_text(encoding="utf-8"))
    scenario["InitialPopulation"], scenario["Multiverse"] = people, {"Incursions": {}}

    def fresh(number):
        scenario["Seed"] = 691000 + people + number
        patient("POST", "/worlds/create", {"scenarioJson": json.dumps(scenario), "name": f"Paradas {people} {number}", "periodId": "medieval"})
        call("POST", "/simulation/tick-delta", {"deltaMs": HOUR})
        live(30)

    fresh(0)
    if plain:  # a referência: a vida comum, sem colisão nenhuma, no mesmo passo
        call("POST", "/simulation/speed", {"ticksPerSecond": 24})
        call("POST", "/simulation/resume")
        pauses = watch(clock, lambda: True, after=plain * DAY)
        call("POST", "/simulation/pause")
        print(f"{time.strftime('%H:%M:%S')} gente={people} vida comum, {plain} dias: maior parada {pauses.longest * 1000:.0f} ms, mediana {pauses.median * 1000:.0f} ms", flush=True)
        return 0
    bad = 0
    for outcome in ("cicatriz", "destruicao", "fusao", "aniquilacao"):
        if outcome == "aniquilacao":
            fresh(1)  # depois da fusão o mundo tem gente em dobro: a conta é por mil pessoas
        line = patient("POST", "/multiverse/jump", {"toMs": clock() - DAY, "enter": False})["universe"]["id"]
        live(3)
        rift = patient("POST", "/multiverse/incursions", {"universeId": line})["id"]
        call("POST", "/simulation/speed", {"ticksPerSecond": 24})
        call("POST", "/simulation/resume")
        ended, broke = threading.Event(), []
        if outcome == "aniquilacao":  # os dois acabam: o chão de quem joga some, e ele passa ao refúgio
            player = call("POST", "/sessions")["playerId"]
            for npc in range(1, people + 1):
                try:
                    call("POST", f"/players/{npc}/incarnate", {"playerId": player})
                    break
                except RuntimeError:
                    continue
            else:
                raise RuntimeError("ninguém aceitou ser conduzido")

        def finish(rift=rift, outcome=outcome, ended=ended, broke=broke):
            try:
                time.sleep(0.5)
                patient("POST", f"/multiverse/incursions/{rift}/end", {"outcomeId": outcome})
                while next(r for r in call("GET", "/multiverse/incursions") if r["id"] == rift)["endedMs"] is None:
                    time.sleep(0.05)
                ended.set()
            except Exception as error:  # noqa: BLE001 - quem morre calado foi o defeito do medidor antigo
                broke.append(str(error))

        threading.Thread(target=finish, daemon=True).start()
        pauses = watch(clock, ended.is_set, after=3 * DAY)
        call("POST", "/simulation/pause")
        if outcome == "aniquilacao":
            try:
                call("GET", f"/players/{player}/pose")
            except RuntimeError as error:
                broke.append(f"quem joga ficou sem corpo: {error}")
        errors = pauses.failures + broke
        late = pauses.longest * 1000 > limit_ms or not ended.is_set() or bool(errors)
        bad += late
        print(f"{time.strftime('%H:%M:%S')} gente={people} {outcome}: maior parada {pauses.longest * 1000:.0f} ms, mediana {pauses.median * 1000:.0f} ms, "
              f"erros {len(errors)}{'' if ended.is_set() else ', NÃO ACABOU'} {'REPROVOU' if late else 'OK'}", flush=True)
        for why in errors[:2]:
            print(f"  {why}", flush=True)
    return 1 if bad else 0


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8", newline="\n")
    if sys.argv[1:] == ["selftest"]:
        sys.exit(1 if selftest() else 0)
    parser = argparse.ArgumentParser(description="Maior parada do mundo aberto numa colisão de universos")
    parser.add_argument("port", type=int)
    parser.add_argument("token")
    parser.add_argument("--people", type=int, default=1000)
    parser.add_argument("--limit", type=float, default=250)
    parser.add_argument("--plain", type=int, default=0, metavar="DIAS", help="só a vida comum, sem colisão: a referência do mesmo número de pessoas")
    options = parser.parse_args()
    sys.exit(measure(options.port, options.token, options.people, options.limit, options.plain))
