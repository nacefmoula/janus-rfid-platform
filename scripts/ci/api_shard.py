#!/usr/bin/env python3
"""Partage les tests de l'API entre plusieurs machines : `api_shard.py <part> <nombre de parts>` écrit le filtre de `dotnet test`.

La liste vient du code : une nouvelle classe de tests n'a rien à déclarer. La dernière part prend tout ce que les autres ne
prennent pas, si bien qu'aucun test ne peut être oublié, même si cette lecture se trompe.
"""
import re
import sys
from collections import Counter
from pathlib import Path

TESTS = Path(__file__).resolve().parents[2] / "tests" / "Janus.Api.Tests"
CASE = re.compile(r"^\s*\[(?:Fact|Theory|InlineData)", re.M)
CLASS = re.compile(r"^public (?:sealed |partial |static )*class (\w+)", re.M)


def weigh() -> Counter:
    """Nombre de cas par classe : une mesure suffisante du temps, qui n'a pas à être tenue à jour."""
    weights: Counter = Counter()
    for file in TESTS.rglob("*.cs"):
        text = file.read_text(encoding="utf-8")
        starts = [(match.start(), match[1]) for match in CLASS.finditer(text)]
        for (start, name), (end, _) in zip(starts, starts[1:] + [(len(text), "")]):
            if cases := len(CASE.findall(text, start, end)):
                weights[name] += cases
    return weights


def share(weights: Counter, count: int) -> list[list[str]]:
    """Les plus lourdes d'abord, chacune à la part la moins chargée."""
    shards: list[list[str]] = [[] for _ in range(count)]
    loads = [0] * count
    for name, weight in sorted(weights.items(), key=lambda item: (-item[1], item[0])):
        lightest = loads.index(min(loads))
        shards[lightest].append(name)
        loads[lightest] += weight
    return shards


def main() -> None:
    part, count = int(sys.argv[1]), int(sys.argv[2])
    if not 1 <= part <= count:
        sys.exit(f"Part {part} sur {count} : impossible.")
    shards = share(weigh(), count)
    if part < count:
        print("|".join(f"FullyQualifiedName~.{name}." for name in sorted(shards[part - 1])))
    else:
        others = sorted(name for shard in shards[:-1] for name in shard)
        print("&".join(f"FullyQualifiedName!~.{name}." for name in others))


if __name__ == "__main__":
    main()
