# UML diagrams in ClickTrail

ClickTrail draws UML diagrams in videos: you write the diagram as short lines of text in a diagram scene, and
ClickTrail lays it out, draws it with a pen, and checks it. This folder says which UML it follows, how far, and how
each rule is tested.

| File | What it holds |
|---|---|
| [notation.md](notation.md) | The notation reference sheet: every box, line and mark ClickTrail draws, the clause it comes from, and the project's own styling choices. |
| [matrix.md](matrix.md) | The clause-to-test matrix: each rule, where it is drawn, the fixture that shows it, the fault test that proves the check works, and its status. |
| [tasks.md](tasks.md) | The 100 benchmark tasks (14 diagram kinds plus cross-family tasks) and where each one stands. |
| [layout.md](layout.md) | How the layout engine places boxes and runs lines: each stage's formula, the paper it comes from, the constants, and the measured results. |
| [fixtures/](fixtures) | One video composition per kind of diagram. Each one renders like any other composition. |

## The standard

- **Version:** UML 2.5.1, the latest formal release. Document formal/2017-12-05, dated December 2017, 796 pages.
- **Checked on:** 2026-12-20. The specification index lists 2.5.1 as the current formal version, with no later
  formal release. The clause numbers in these pages were read on that day from the specification's own outline (its
  bookmarks), and each notation rule the tests use was checked against the words of its clause.
- **Machine-readable files:** the specification also has XMI files of its metamodel. ClickTrail does not read or
  write XMI (see the claims below).

## What ClickTrail claims

Clause 2 (Conformance) names five kinds of conformance. ClickTrail is a video maker that draws UML; it claims part of
one kind, and none of the others.

| Kind of conformance | ClickTrail's claim | Status |
|---|---|---|
| Concrete syntax (drawing UML notation, and changing it) | **Partial.** ClickTrail draws the notation listed in [notation.md](notation.md) from diagram text or JSON, and draws it again when the text changes. Only the rows of [matrix.md](matrix.md) marked *checked* have evidence. | Open |
| Abstract syntax (the UML metamodel and its constraints) | None. The diagram model is a graph of boxes and lines with UML kinds, not the full metamodel, and it does not check every well-formedness rule. | Not claimed |
| Model interchange (XMI) | None. | Not claimed |
| Diagram interchange (Annex B) | None. | Not claimed |
| Semantic conformance | None. | Not claimed |

Where the standard leaves something open (font, colour, spacing, corner radius, line weight), ClickTrail makes its own
choice and says so in [notation.md](notation.md). It does not claim any of those choices is "the" UML style.

## How the checks work

1. **A record of what was drawn.** As the renderer draws a diagram it keeps a record (`DiagramRecord`) of every box
   (its outline and where it is), every line (the two boxes of the model it joins, in the model's order, and its
   pattern), every mark at a line's end (its kind, which box it touches, where its point is and which way it points),
   and every piece of text (what it says, its role, and what it belongs to).
2. **Rules from the standard.** `UmlRules` checks the record against the model and the notation rules: each
   relationship drawn, from outline to outline, dashed or solid as it must be, with the right mark at the right end
   touching the right box, multiplicities by their own ends, guards on their own branches near the tail, and no words
   over boxes, lines or other words. The rules are written from the standard's text, not from the renderer's own
   table, so that a mistake in the renderer cannot pass its own test.
3. **The pixels.** `UmlPixels` checks the frame itself: a filled mark must be filled on the picture, a hollow one
   hollow, a dashed line broken again and again, a solid one not.
4. **The checks are checked.** `UmlCheckProofTests` breaks a correct drawing on purpose (turns a triangle round,
   fills a hollow diamond, swaps two multiplicities, moves a guard to its sibling branch or to the head of its own
   line, takes away a dash, leaves out an arrowhead, pulls a line off its box, draws a line on top of another, puts a
   small step in a line) and confirms each fault is caught for the reason it was put in.
5. **Every fixture, every scene.** `UmlFixtureTests` draws every scene of every fixture through the same composition
   and renderer a video uses, and runs all the rules and pixel checks on it. It also draws an order composed of order
   lines in all four layout directions and checks the diamond stays at the order, pointing into it, with "1" and
   "1..*" beside their own ends.

## Reproduce

Run from the repository folder. The test project pins the C# build tools in `global.json`.

Every UML test:

```powershell
dotnet test tests/ClickTrail.Tests --filter "FullyQualifiedName~ClickTrail.Tests.Uml"
```

The gallery (a picture of every fixture scene, saved in `artifacts/uml-gallery`):

```powershell
$env:CT_UML_GALLERY = "$PWD/artifacts/uml-gallery"; dotnet test tests/ClickTrail.Tests --filter "FullyQualifiedName~UmlFixtureTests"
```

A fixture as a video:

```powershell
ClickTrail video render docs/uml/fixtures/class.json --out class.mp4
```

## What is not done yet

[tasks.md](tasks.md) has the full list. In short: timing, communication, composite structure, profile and interaction
overview diagrams are not drawn yet; deployment diagrams are drawn with zones and icons rather than UML nodes and
artifacts; sequence diagrams are drawn but not yet in the record, so the rules do not check them; and many parts of the
kinds that are drawn (role names, navigability crosses, qualifiers, association classes, ports, history, choice and
junction, regions, pins, signals, fragments beyond alt/loop/opt/par) are still to come.
