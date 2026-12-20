# Clause-to-test matrix

Each notation rule of UML 2.5.1 that ClickTrail draws, or should draw, with its evidence. Clause numbers are those of
UML 2.5.1 (checked 2026-12-20).

Columns:
- **Clause:** where the rule is in the standard.
- **Model condition:** when the rule applies.
- **Visual form:** what must be drawn (R: required, P: permitted).
- **Drawn in:** the code that draws it.
- **Fixture:** a scene that shows it (in docs/uml/fixtures).
- **Fault test:** the deliberate fault that the check catches.
- **Status:**
  - *checked*: rule and pixel checks pass on the fixture, and a fault test proves the check.
  - *partly checked*: some of the visual form is checked.
  - *drawn, unverified*: drawn, but no check yet.
  - *not drawn*: not drawn yet.
  - *deviation*: drawn in a way the standard does not allow.

The checks are in tests/ClickTrail.Tests/Uml: rules (`UmlRules`), pixels (`UmlPixels`), fixtures (`UmlFixtureTests`) and
fault tests (`UmlCheckProofTests`). "Renderer" below means src/ClickTrail.Windows/CompositionRenderer.Diagrams.cs.

## Relationships and their ends

| Clause | Model condition | Visual form | Drawn in | Fixture | Fault test | Status |
|---|---|---|---|---|---|---|
| 9.2.4 | Generalization | R: solid line, hollow triangle at the general classifier, pointing to it | Renderer (edge loop); `UmlNotation` | class 1; proof fixture (CardPayment, CashPayment to Payment) | triangle turned round (`marker-end`) | checked |
| 9.2.4 | Several generalizations to one parent | P: shared target style (one triangle) or separate | Renderer (`trunks`) | class 1 (Dog and Cat to Animal) | none | drawn, unverified |
| 7.7.4, 10.4.4 | Realization | R: dashed line, hollow triangle at the realized element | Renderer; `UmlNotation` | class 1 (Dog to Pet); proof fixture | dash taken away, caught in the record (`line-dash`) and in the pixels (`line-pattern`) | checked |
| 7.7.4 | Dependency | R: dashed line, open arrowhead at the supplier | Renderer; `UmlNotation` | class 1 (Dog to Food) | arrowhead left out (`marker-count`) | checked |
| 7.7.4 | Usage «create» | R: dependency with the keyword «create» | Renderer (`ShownLabel`) | none | none | drawn, unverified |
| 11.5.4 | Association, navigable end | R: solid line; an open arrowhead marks a navigable end | Renderer | class 1 (Owner to Dog) | arrowhead left out (`marker-count`) | checked |
| 11.5.4 | Association end not navigable | P: a small x at that end | none | none | none | not drawn (task 5) |
| 11.5.4 | Composite aggregation | R: filled diamond at the whole's end | Renderer | class 1, class 2 to 5 (four directions) | (see the next row) | checked |
| 11.5.4 | Shared aggregation | R: hollow diamond at the whole's end | Renderer | class 1 (Shelter, Dog); proof fixture | hollow diamond filled, caught in the record (`marker-kind`) and in the pixels (`marker-fill`) | checked |
| 11.5.4 | Multiplicity of an end | R: shown near its own end | Renderer (`MultiplicityAt`, side choice) | class 1, class 2 to 5 | multiplicities swapped (`multiplicity-end`) | checked |
| 11.5.4 | Role name of an end | R: near its own end | none | none | none | not drawn (task 1) |
| 11.5.4 | Association name | R: near the middle, not near an end | Renderer (labels) | class 1 ("owns") | none | drawn, unverified |
| 11.5.4 | Ternary association | R: a diamond with a line to each end | none | none | none | not drawn (task 10) |
| 11.5.4 | End owned by a classifier | P: a small dot at that end | none | none | none | not drawn (task 5) |
| 7.2.4 | Comment and its link | R: note with its corner bent; dashed line, no arrowhead | Renderer | class 1 (Tip to Tail) | (dash rule shared with realization) | partly checked |
| 7.4.4 | Package import, private import | R: dashed arrow to the imported package; «import», or «access» when private | Renderer | package 1 | (dash and arrowhead rules) | partly checked: the keyword's words are not checked |
| 12.2.4 | Package merge | R: dashed line, open arrowhead to the merged package, «merge» | none | none | none | not drawn (task 18) |
| 10.4.4 | Provided interface | R: a ball on a solid line from the classifier | Renderer (`BallOf`, `IntoBall`) | component 1 | none | drawn, unverified |
| 10.4.4 | Required interface | R: a socket on a solid line from the classifier | Renderer (`Socket`) | component 1 | (socket counted by `marker-count`) | partly checked |
| 15.2.4 | Activity edge | R: line with an open arrowhead | Renderer | activity 1, 2 | arrowhead left out (rule shared) | checked |
| 15.2.4 | Guard | R: text in square brackets near the tail of its line | Renderer (`ShownLabel`, guard spots) | activity 1, 2 | guard moved to its sibling branch (`guard-branch`); guard moved to the head of its own line (`guard-tail`) | checked |
| 14.2.4 | Transition with trigger and guard | R: arrow from source to target state, its label beside it | Renderer | state 1 | (arrowhead rule) | partly checked: the label's owner is not checked |
| 18.1.4 | Include | R: dashed arrow with an open head to the included use case, «include» | Renderer, use-case layout | use-case 1 | (dash and arrowhead rules) | partly checked |
| 18.1.4 | Extend | R: dashed arrow with an open head from the extending to the extended use case, «extend» | Renderer | use-case 1 | (dash and arrowhead rules) | partly checked |
| 9.8.4 | Link between instances | R: solid path between the instances | Renderer | object 1 | (solid and no mark) | checked |

## Boxes

| Clause | Model condition | Visual form | Drawn in | Fixture | Fault test | Status |
|---|---|---|---|---|---|---|
| 9.2.4, 11.4.4 | Class | R: rectangle, name, compartments split by lines | Renderer (box loop) | class 1 | none | drawn, unverified |
| 9.2.4 | Abstract classifier | R: name in italics | Renderer | class 1 (Animal) | none | drawn, unverified |
| 9.2.4, 10.4.4 | Interface | R: «interface» above the name | Renderer | class 1 (Pet) | none | drawn, unverified |
| 9.8.4 | Instance specification | R: `name : Classifier` underlined; slots | Renderer | object 1 | none | drawn, unverified |
| 9.8.4 | Anonymous instance | R: an underlined `: Classifier` | none | none | none | not drawn (task 12) |
| 12.2.4 | Package | R: folder with a tab on the left of its top | Renderer (`Folder`), zones | package 1, 2 | none | drawn, unverified |
| 11.6.4 | Component | P: rectangle with «component», or with the component icon | Renderer (`ComponentMark`) | component 1 | none | drawn, unverified |
| 14.2.4 | State, with internal activities | R: rounded rectangle; compartments split by a line | Renderer | state 1 | none | drawn, unverified |
| 16.2.4 | Action | R: rectangle with rounded corners | Renderer | activity 1, 2 | none | drawn, unverified |
| 15.3.4 | Initial node | R: filled circle | `DrawShaped` | activity 1, 2; state 1 | none | drawn, unverified |
| 15.3.4 | Activity final | R: filled circle in a ring | `DrawShaped` | activity 1, 2; state 1 | none | drawn, unverified |
| 15.3.4 | Flow final | R: circle with an X inside | none | none | none | not drawn (task 53) |
| 15.3.4 | Decision and merge | R: diamond | `DrawShaped`, `Diagrams.WithMerges` | activity 1, 2 | none | drawn, unverified |
| 15.3.4 | Fork and join | R: a line segment | Renderer (bars) | activity 1 | none | drawn, unverified |
| 15.6.4 | Partition | P: swim lanes | `DrawFrames` | activity 1 | none | drawn, unverified |
| 18.1.4 | Use case | R: ellipse with its name | `DrawShaped` | use-case 1 | lines end on the ellipse's outline (`line-end`) | partly checked |
| 18.1.4 | Subject | R: rectangle, name in the top-left corner | `DrawFrames` | use-case 1 | none | drawn, unverified |
| 18.1.4 | Actor | P: stick figure | `DrawShaped` | use-case 1 | none | drawn, unverified |
| 19.4.4 | Node, device, execution environment | R: a three-dimensional box | none (zones and icons are drawn instead) | deployment 1 | none | deviation (tasks 33 to 38) |
| 19.3.4 | Artifact | R: rectangle with «artifact» or the document icon | none | none | none | not drawn |

## Whole diagram

| Clause | Model condition | Visual form | Drawn in | Fixture | Fault test | Status |
|---|---|---|---|---|---|---|
| 11.5.4 and others | Any relationship | every relationship of the model is drawn, from the outline of its first box to the outline of its second, in the model's order | Renderer, `DiagramRecord` | every fixture scene | line pulled off its box (`line-end`); mark left out (`marker-count`) | checked |
| (readability) | Any diagram | no words over boxes, other words or lines; no line through a box that is not one of its ends | Renderer (label placement, routing) | every fixture scene | none | checked on all fixtures, no fault test yet |
| (readability) | Any diagram | no two lines on top of each other (the opposite ways, or with no box in common); no step aside of less than 8 pixels before a line goes on the same way | `ChannelRouter`, `DiagramLayout` (see [layout.md](layout.md)) | every fixture scene and 18 random graphs | a line drawn back along another, and along it (`line-along`); a 3-pixel step (`line-step`) | checked |
| (layout) | Any direction | meaning stays with the model's ends whichever way the layers run | `DiagramLayout`, Place (mirror) | class 2 to 5 | none (the four-direction test compares the drawings) | checked |
| (layout) | Same input | the same picture, pixel for pixel | everything | class 1 drawn twice | none | checked |
| Annex A | Diagram frame and heading | P: a frame with a heading such as `class Shop` | none | none | none | not drawn |
| 17.8.1 | Sequence diagram | lifelines, message heads by kind, fragments | src/ClickTrail.Windows/CompositionRenderer.Sequences.cs | sequence 1 | none | drawn, unverified (not in the record yet) |
| 17.9.1 | Communication diagram | | none | none | none | not drawn |
| 17.10.1 | Interaction overview diagram | | none | none | none | not drawn |
| 17.11.1 | Timing diagram | | none | none | none | not drawn |
| 11.2.4, 11.3.4 | Composite structure: parts, ports, connectors | | none | none | none | not drawn |
| 12.3.4 | Profile: stereotypes, extensions | | none | none | none | not drawn |
