# UML notation reference sheet

Everything ClickTrail draws in a UML diagram, what UML 2.5.1 requires of it, and the choices ClickTrail makes where
the standard leaves them open. The same table is in code as `UmlNotation` (src/ClickTrail.Core/Video/UmlNotation.cs),
which the renderer reads. Clause numbers are those of UML 2.5.1.

Each row says which of three things it is:

- **Required:** the standard says it must be drawn this way.
- **Permitted:** the standard allows this form among others.
- **Style:** the standard leaves it open; this is ClickTrail's choice.

## Relationships

How to write them in diagram text: `A -> B` (uses), `A -- B` (line), `A --|> B` (inherits), `A ..|> B` (implements),
`A ..> B` (depends), `A *-- B` (A contains B), `A o-- B` (A aggregates B), `X provides I`, `X requires I`.
Multiplicities go in quotes beside each end: `Library "1" -> "0..*" Book: holds`.

| Relationship | Line | Mark, and at which end | Clause | Kind |
|---|---|---|---|---|
| Association, navigable at B (`->`) | solid | open arrowhead at B | 11.5.4 | Required (the open head means navigable) |
| Association with no navigability shown, or a link (`--`) | solid | none | 11.5.4, 9.8.4 | Required |
| Generalization (`--|>`) | solid | hollow triangle at the general classifier (B) | 9.2.4 | Required |
| Several generalizations to one parent | one shared trunk into one triangle | | 9.2.4 | Permitted ("shared target style"; the separate style is also allowed) |
| Realization, interface realization (`..|>`) | dashed | hollow triangle at the realized element (B) | 7.7.4, 10.4.4 | Required |
| Dependency (`..>`) | dashed | open arrowhead at the supplier (B) | 7.7.4 | Required |
| Usage «create» (style `creates`) | dashed, keyword «create» | open arrowhead at the supplier | 7.7.4 | Required |
| Composition (`A *-- B`) | solid | filled diamond at the whole (A) | 11.5.4 | Required |
| Shared aggregation (`A o-- B`) | solid | hollow diamond at the whole (A) | 11.5.4 | Required |
| Required interface (`X requires I`) | solid | socket (half circle) at the interface | 10.4.4 | Required |
| Provided interface (`X provides I`) | solid | the interface drawn as a ball | 10.4.4 | Required |
| Package import (`P ..> Q: «import»`), private import (`«access»`) | dashed | open arrowhead at the imported package | 7.4.4 | Required |
| Comment link (any line to a note) | dashed | none | 7.2.4 | Required |
| Activity edge | solid | open arrowhead at the target | 15.2.4 | Required |
| Guard on an activity edge | text in square brackets near the tail of the line | | 15.2.4 | Required |
| Transition | solid | open arrowhead at the target state | 14.2.4 | Required |
| Include (`A ..> B: include`) | dashed, keyword «include» | open arrowhead at the included use case | 18.1.4 | Required |
| Extend (`A ..> B: extend`) | dashed, keyword «extend» | open arrowhead at the extended use case | 18.1.4 | Required |

## Boxes

| Element | Outline | Name and keyword | Clause | Kind |
|---|---|---|---|---|
| Class | rectangle, compartments split by lines | name centred, bold | 9.2.4, 11.4.4 | Required (no keyword is needed for a class) |
| Abstract class | rectangle | name in italics | 9.2.4 | Required |
| Interface | rectangle | «interface» above the name | 10.4.4 | Required |
| Object (instance specification) | rectangle | `name : Classifier`, underlined; slots `name = value` | 9.8.4 | Required |
| Comment (note) | rectangle with the top right corner bent | the comment's text | 7.2.4 | Required |
| Package | folder: a large rectangle with a tab on the left of its top | name in the body; in the tab when members are shown | 12.2.4 | Required |
| Component | rectangle with the component icon in its corner | the keyword «component» hidden, as the icon is shown | 11.6.4 | Permitted (keyword or icon) |
| State | rectangle with rounded corners; compartments split by a line (`do /`, `entry /`) | name centred | 14.2.4 | Required |
| Action | rectangle with rounded corners | the action's name | 16.2.4 | Required |
| Initial node, initial pseudostate | filled circle | | 15.3.4, 14.2.4 | Required |
| Activity final, final state | filled circle inside a ring | | 15.3.4, 14.2.4 | Required |
| Decision and merge | diamond; a merge is drawn where two flows meet before one action | the decision's question beside it, or inside it | 15.3.4 | Required |
| Fork and join | a thick line segment across the branches | | 15.3.4 | Required |
| Use case | ellipse | name inside | 18.1.4 | Required (the name may also go below) |
| Subject (system boundary) | rectangle | name in the top-left corner | 18.1.4 | Required |
| Actor | stick figure | name below | 18.1.4 | Permitted (a rectangle with «actor» is also allowed) |
| Partition (swim lane) | a band with its name in a header strip | | 15.6.4 | Permitted |

Sequence diagrams (17.8.1): participants are rectangles with square corners heading dashed lifelines; a call is a
solid line with a filled head, a reply a dashed line with an open head, an asynchronous message a solid line with an
open head; activations are narrow bars on the lifeline; `alt`, `opt`, `loop` and `par` are frames with the operator in
a pentagon tab and operands split by dashed lines. These are drawn but not yet in the record (see matrix.md).

## Style (the standard leaves these open)

All sizes are in units of one pixel on a 1080-line frame, before the whole diagram is scaled to fit the frame.

| What | ClickTrail's choice |
|---|---|
| Line weight | relationships 2.2, box outlines 2.5 |
| Dashes | 3.2 line widths drawn, 2.4 left out, laid from the arrowhead back so dashes on a shared trunk line up |
| Arrowheads | open head about 20 long and 22 across; triangle 22 long, 25.5 across, filled with the box colour |
| Diamonds | 35 long, 18.5 across; drawn from the box's outline outward |
| Socket and ball | a half circle round a ball 30 across |
| Corners | actions 16, states 26, everything else square |
| Text | names in a sans-serif face, bold; members, slots and activities in a fixed-width face; labels on lines 20 (26 in state, flow and use-case diagrams) |
| Room between parallel lines | at least 22 |
| Room between arrowheads on one side of a box | at least 40 |
| Room between a label and another line | at least 8 |
| Multiplicities | wholly to one side of their line, 10 past the box's edge and 18 beside the line, on the side with the most room |
| Colours | class-like boxes outlined in yellow, interfaces blue, abstract classes violet, objects green, notes yellow-filled; lines a light grey; the page dark blue by default |
| Directions | layers run down, right, up or left; up and left are down and right seen in a mirror, words still upright |
