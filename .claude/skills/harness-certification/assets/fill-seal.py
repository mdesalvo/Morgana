"""Fills seal-template.svg for one front of a harness run.

Usage: python3 -I fill-seal.py <passed> <total> <FAMILY> "<MODELS>" <out.svg>
  passed/total  billed scenarios held and run on that front
  FAMILY        the model family, in capitals (CLAUDE, GEMINI)
  MODELS        the exercised models, in capitals, joined by " · " (HAIKU 5.5 · SONNET 5.5)
"""
import math
import pathlib
import sys

# Colour of the seal by percentage: a continuous blend between these stops, red up to 60%
# and the reference green at 100%. Each stop carries its own light tint for the label under the figure.
STOPS = [
    (0, "#b91c1c", "#fee2e2"),
    (60, "#b91c1c", "#fee2e2"),
    (75, "#ea580c", "#ffedd5"),
    (87, "#ca8a04", "#fef9c3"),
    (95, "#65a30d", "#ecfccb"),
    (100, "#15803d", "#dcfce7"),
]


def blend(low, high, fraction):
    channels = [(int(low[i:i + 2], 16), int(high[i:i + 2], 16)) for i in (1, 3, 5)]
    return "#" + "".join(f"{round(a + (b - a) * fraction):02x}" for a, b in channels)


def colours(percent):
    for (low_at, low_colour, low_tint), (high_at, high_colour, high_tint) in zip(STOPS, STOPS[1:]):
        if low_at <= percent <= high_at:
            fraction = (percent - low_at) / (high_at - low_at)
            return blend(low_colour, high_colour, fraction), blend(low_tint, high_tint, fraction)
    raise ValueError(percent)


passed, total, family, models, out = int(sys.argv[1]), int(sys.argv[2]), sys.argv[3], sys.argv[4], sys.argv[5]
# Rounded down to one decimal, so that nothing short of every scenario ever reads 100%.
percent = math.floor(passed * 1000 / total) / 10
figure = "100%" if passed == total else f"{percent:.1f}%"
# Certified only when every scenario held; anything less is tested.
verb = "CERTIFIED" if passed == total else "TESTED"
colour, tint = colours(percent)
model_list = " and ".join(f"{family.title()} {m.strip().title()}" for m in models.split("·"))
label = f"{verb.title()} on {family.title()}: {figure} prompt harness on {model_list}"
template = (pathlib.Path(__file__).parent / "seal-template.svg").read_text(encoding="utf-8")
seal = (template.replace("{{TOP}}", f"{verb} ON {family}").replace("{{BOTTOM}}", models)
        .replace("{{PERCENT}}", figure).replace("{{COLOR}}", colour).replace("{{TINT}}", tint)
        .replace("{{LABEL}}", label))
pathlib.Path(out).write_text(seal, encoding="utf-8")
print(f"{verb} {figure} {colour}")
