---
name: harness-certification
description: Issues Morgana's certification seal for one model family after a PromptHarness run on a release, as a transparent PNG attached to the release. Use when the user says things like "certify the release", "make the certification seal", "prepare the badge for <provider>", "ricertifica", "bollino di certificazione".
---

# harness-certification

The seal states one fact: on this release, the whole PromptHarness held on the named models. It is
attached to the GitHub release, so the release carries the version and the date and the seal never
repeats them.

## The reference

`assets/reference-1.0.0-claude.png` is the seal issued for 1.0.0 and the reference for every later
one: a white disc ringed in green (`#15803d`), "100%" and "PROMPT HARNESS" on a green core, the
family on the upper arc ("CERTIFIED ON CLAUDE"), the models on the lower arc ("HAIKU 5.5 · SONNET 5.5").
`assets/seal-template.svg` is that seal with three placeholders: `{{TOP}}`, `{{BOTTOM}}` and
`{{LABEL}}`, the accessible title. Colours, sizes and layout are fixed: a new seal changes only the
three placeholders.

## When a seal may be issued

A seal is a claim and every word of it must be true:

1. **One front, all green.** Every group of the harness ran on that front for this release and held
   at its own threshold: the deterministic groups, the blocking groups and every billed group. A
   scenario that failed for a defect of the scenario itself counts once it has been fixed, committed
   and rerun green on that front. A red that was not fixed means no seal.
2. **Only the models the run exercised.** A model is named only if the run reached it: the tier of
   each agent's `[RequiresLLMTier]`, the tier that `Morgana:ActorSystem:Tier` names and the judge's
   tier (`Efficiency`). A tier that is declared and validated at startup but that no agent and no
   framework role calls is never named. On 1.0.0 that left out Claude Opus 5.5, the Performance tier.
3. **"Certified on", never "by".** The upper arc names the model family the harness ran on
   ("CERTIFIED ON CLAUDE"). The certifier is Morgana's harness: the seal never says or suggests that
   the vendor certified anything and never carries a vendor's logo.

## Procedure

1. Read the run's results per front and check the three conditions above. Report any condition that
   fails and stop there.
2. Fill the template: `{{TOP}}` is `CERTIFIED ON <FAMILY>` in capitals, `{{BOTTOM}}` the exercised
   models in capitals joined by ` · ` (family name omitted), `{{LABEL}}` the same claim in a sentence
   ("Certified on Claude: 100% prompt harness on Claude Haiku 5.5 and Claude Sonnet 5.5").
3. Render it beside the reference and look at both: the lower arc holds about 22 characters at the
   template's spacing. A longer text that runs past the arc's ends is shortened (for instance by
   dropping a repeated version suffix) rather than resized.
4. Export with `assets/export-png.sh <filled.svg> <out.png>`: a 1024x1024 PNG on a transparent
   background. The script renders through headless Firefox because librsvg draws no text along a
   path. Rendered from the template filled as in the reference, it reproduces the reference pixel
   for pixel.
5. Name the file `morgana-<version>-certified-on-<family>.png` in lower case. Deliver it on the
   user's Desktop. The SVG is not delivered: its text falls back to whatever sans-serif font the
   viewer has, while the PNG looks the same everywhere.
6. Show the result to the user before calling it done.