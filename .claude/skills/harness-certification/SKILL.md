---
name: harness-certification
description: Issues Morgana's harness seal for one model family after a PromptHarness run on a release, as a transparent PNG attached to the release: "certified" when every scenario held, "tested" with its percentage otherwise. Use when the user says things like "certify the release", "make the certification seal", "prepare the badge for <provider>", "ricertifica", "bollino di certificazione".
---

# harness-certification

The seal states one fact: on this release, this share of the PromptHarness held on the named models.
It is attached to the GitHub release, so the release carries the version and the date and the seal
never repeats them.

## The reference

`assets/reference-1.0.0-claude.png` is the seal issued for 1.0.0 and the reference for every later
one: a white disc ringed in colour, the percentage and "PROMPT HARNESS" on a core of the same colour,
the verdict and the family on the upper arc ("CERTIFIED ON CLAUDE"), the models on the lower arc
("HAIKU 5.5 · SONNET 5.5"). `assets/seal-template.svg` is that seal with its variable parts left as
placeholders and `assets/fill-seal.py` fills them. Sizes and layout are fixed.

## What the seal measures

**The percentage** is the share of billed scenarios that held at their own threshold on that front:
every scenario of every group that calls a model, the blocking groups included. The smoke group and
the deterministic groups are left out: they call no model, so they would raise the figure while
saying nothing about the provider. A scenario that failed for a defect of the scenario itself counts
once it has been fixed, committed and rerun on that front. The figure is rounded down to one decimal,
so nothing short of every scenario ever reads 100%.

**The verdict** follows from it: `CERTIFIED ON <FAMILY>` at 100% alone, `TESTED ON <FAMILY>` below.

**The colour** is a continuous blend between fixed stops: red up to 60%, orange at 75%, ochre at
87%, yellow green at 95% and the reference green at 100%. The ring, the core and the arcs take the
colour, the label under the figure a light tint of it. The script computes both.

## When a seal may be issued

Every word of a seal must be true:

1. **One front, run whole.** Every group of the harness ran on that front for this release. A seal
   built on a partial run would measure only the groups that happened to run.
2. **Only the models the run exercised.** A model is named only if the run reached it: the tier of
   each agent's `[RequiresLLMTier]`, the tier that `Morgana:ActorSystem:Tier` names and the judge's
   tier (`Efficiency`). A tier that is declared and validated at startup but that no agent and no
   framework role calls is never named. On 1.0.0 that left out Claude Opus 5.5, the Performance tier.
3. **"On", never "by".** The upper arc names the model family the harness ran on. The certifier is
   Morgana's harness: the seal never says or suggests that the vendor certified or tested anything
   and never carries a vendor's logo.

## Procedure

1. Read the run's results for the front, check the conditions above and count the billed scenarios
   that held and those that ran. Report any condition that fails and stop there.
2. Fill the template:
   `python3 -I assets/fill-seal.py <held> <ran> <FAMILY> "<MODELS>" <filled.svg>`. `FAMILY` is in
   capitals (`CLAUDE`, `GEMINI`), `MODELS` the exercised models in capitals joined by ` · ` with the
   family name omitted (`HAIKU 5.5 · SONNET 5.5`). The script writes the verdict, the figure, the
   colours and the accessible title.
3. Render it beside the reference and look at both: the lower arc holds about 26 characters at the
   template's spacing. A longer text that runs past the arc's ends is shortened (for instance by
   dropping a repeated version suffix) rather than resized.
4. Export with `assets/export-png.sh <filled.svg> <out.png>`: a 1024x1024 PNG on a transparent
   background. The script renders through headless Firefox because librsvg draws no text along a
   path. `fill-seal.py 217 217 CLAUDE "HAIKU 5.5 · SONNET 5.5"` exported this way reproduces the
   reference pixel for pixel.
5. Name the file `morgana-<version>-certified-on-<family>.png` or
   `morgana-<version>-tested-on-<family>.png` after its verdict, in lower case. Deliver it on the
   user's Desktop. The SVG is not delivered: its text falls back to whatever sans-serif font the
   viewer has, while the PNG looks the same everywhere.
6. Show the result to the user before calling it done.