# The 100 benchmark tasks

Each task needs a fixture, a rendered diagram, and assertions on the feature it names, run through the same
composition and renderer a video uses. Status:
- **done:** all three exist and pass.
- **partial:** some of the feature is drawn and checked.
- **open:** not started, or the notation is not drawn yet.

Last reviewed: 2026-12-20. Done 3, partial 20, open 77.

## Class diagrams

| # | Task | Status | Evidence, or what is missing |
|---|---|---|---|
| 1 | Library catalog: attributes, operations, role names, multiplicities by their ends | partial | Multiplicities by their ends are checked (class 1, `multiplicity-end`); role names are not drawn yet. |
| 2 | Payment hierarchy: both triangles point to `Payment` after a change of direction | partial | Triangles checked in one direction (proof fixture); not yet in four directions. |
| 3 | Interface and dependency: realization and dependency, distinct heads, dashed | done | Proof fixture: `marker-kind`, `line-dash`, `line-pattern`; fault tests take a dash and a head away. |
| 4 | Whole and part: composition beside shared aggregation, diamond fill, whole end | done | Proof fixture: `marker-end`, `marker-fill`; fault test fills the hollow diamond. |
| 5 | Navigable, non-navigable and unspecified ends; end ownership | open | The x for non-navigable ends and the ownership dot are not drawn. |
| 6 | Qualified association | open | Qualifiers are not drawn. |
| 7 | Association class | open | Not drawn. |
| 8 | Reflexive association with two roles | open | Self-loops are drawn; role names are not. |
| 9 | Template, binding, static, derived, parameter directions | open | Members are shown as written; the conventions are not checked. |
| 10 | Ternary association | open | Not drawn. |

## Object diagrams

| # | Task | Status | Evidence, or what is missing |
|---|---|---|---|
| 11 | Named instances with slots and links | partial | object 1 draws them; the underline is drawn but not checked. |
| 12 | Anonymous instance | open | |
| 13 | Three instances through one association | open | |
| 14 | Multi-valued, ordered slot | open | |
| 15 | Two snapshots | open | |

## Package diagrams

| # | Task | Status | Evidence, or what is missing |
|---|---|---|---|
| 16 | Nested namespaces with qualified names | partial | Packages nest (zones inside zones); qualified names are not shown. |
| 17 | «import» and «access», toward the imported package | partial | package 1: dashed, arrowhead at the imported package checked; the keyword's words are not checked. |
| 18 | Package merge | open | |
| 19 | Element import with an alias | open | |
| 20 | Deep nesting, dependencies across two trees | open | |

## Component diagrams

| # | Task | Status | Evidence, or what is missing |
|---|---|---|---|
| 21 | Provided and required interfaces | partial | component 1: socket counted and placed by the rules; ball and socket geometry not measured. |
| 22 | Assembly connector, components swapped | open | |
| 23 | Delegation connector between ports | open | Ports are not drawn. |
| 24 | Component notation variants | open | |
| 25 | Four named ports on one side | open | |
| 26 | Internal and compact views | open | |

## Composite structure diagrams

27 to 32 (vehicle parts, part and reference, repeated part type, nested part, collaboration roles, collaboration
use): **open.** Parts, ports, connectors and collaborations are not drawn yet.

## Deployment diagrams

33 to 38 (execution stack, explicit «deploy», manifestation, communication paths, instance topology, deployment
specification): **open.** ClickTrail draws deployment pictures with zones and icons, not UML nodes (three-dimensional
boxes) and artifacts; that is a deviation to repair.

## Profile diagrams

39 to 43 (metaclass extension, required extension, stereotype inheritance, profile application, stereotype
properties): **open.**

## Use case diagrams

| # | Task | Status | Evidence, or what is missing |
|---|---|---|---|
| 44 | Actors outside the subject, use cases inside, lines to the ellipse outlines | partial | use-case 1: lines end on the ellipse outlines (`line-end`); actors outside the subject are not asserted. |
| 45 | Include | partial | use-case 1: dashed, arrowhead at the included use case; the keyword's words are not checked. |
| 46 | Extend with condition and extension point | partial | Dashed arrow to the extended use case; conditions and extension points are not drawn. |
| 47 | Actor generalization | open | |
| 48 | Use case generalization beside an include | open | |
| 49 | Multiple subjects | open | |
| 50 | Crowded subject: twelve use cases, five actors | open | |

## Activity diagrams

| # | Task | Status | Evidence, or what is missing |
|---|---|---|---|
| 51 | Actions, initial node, guarded decision, merge, activity final; guards on their edges | done | activity 2: guards on their own branches near the tail (`guard-branch`, `guard-tail`); fault tests move a guard to its sibling and to the head. |
| 52 | Fork and join, bar geometry and every flow | partial | activity 1: every flow drawn and checked; bar geometry not measured. |
| 53 | Flow final beside activity final | open | The flow final is not drawn. |
| 54 | Pins and object flow | open | |
| 55 | Three partitions; move an action | partial | Two partitions drawn (activity 1); membership not asserted. |
| 56 | Exception handler | open | |
| 57 | Interruptible region | open | |
| 58 | Expansion region | open | |
| 59 | Loop node | open | |
| 60 | Send signal and accept event | open | |

## State machine diagrams

| # | Task | Status | Evidence, or what is missing |
|---|---|---|---|
| 61 | Transition with trigger, guard and effect | partial | state 1 has trigger and guard; the label's owner is not checked; no effect in the fixture. |
| 62 | Composite state | open | |
| 63 | Orthogonal regions | open | |
| 64 | Shallow and deep history | open | |
| 65 | Choice and junction | open | |
| 66 | Entry and exit points | open | |
| 67 | Internal transition and self-transition | partial | Internal activities (`entry /`, `do /`) are drawn; self-transitions are drawn as loops; not asserted. |
| 68 | Submachine reuse | open | |
| 69 | Protocol state machine | open | |

## Sequence diagrams

| # | Task | Status | Evidence, or what is missing |
|---|---|---|---|
| 70 | Synchronous call and reply | partial | Drawn (filled head for a call, dashed open head for a reply); not in the record, so not checked. |
| 71 | Asynchronous message beside a call | partial | Drawn; not checked. |
| 72 | Nested self-call | partial | Drawn; not checked. |
| 73 | Creation and destruction | open | |
| 74 | `alt` with a nested `opt` | partial | Drawn; not checked. |
| 75 | Loop with bounds and a guard | partial | Drawn; not checked. |
| 76 | `par` | partial | Drawn; not checked. |
| 77 | Interaction use and gates | open | |
| 78 | Found and lost messages | open | |
| 79 | `critical` and `neg` | open | |
| 80 | Time and duration constraints | open | |

## Communication, interaction overview and timing diagrams

81 to 96: **open.** These three kinds are not drawn yet.

## Cross-family tasks

| # | Task | Status | Evidence, or what is missing |
|---|---|---|---|
| 97 | One system in fourteen views | open | |
| 98 | Endpoint reversal in four directions | partial | class 2 to 5 and `An_order_composed_of_order_lines_keeps_its_meaning_in_every_direction`: diamond at the order pointing into it, "1" and "1..*" by their ends, in down, up, right and left. More relationships are still to add. |
| 99 | 200 elements, timed and measured | open | |
| 100 | Edit, undo and export | open | |

Also done, outside the numbered tasks: the checks are proven by fault tests (`UmlCheckProofTests`), and drawing the
same diagram twice gives the same pixels (`Drawing_the_same_diagram_twice_gives_the_same_picture`).
