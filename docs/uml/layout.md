# How ClickTrail lays out a diagram

This page explains the layout engine: how it decides where each box goes and how each line runs. Each stage uses a
method from the research on drawing graphs. The page gives the formula each stage solves, the paper the method comes
from, the constants ClickTrail uses, and how the result is measured. Papers are named by their authors and year.

The code is in `src/ClickTrail.Core/Video`:

| Stage | File | Method |
|---|---|---|
| 1. Break cycles | `Diagrams.cs` | Depth-first search; lines that lead back are turned round |
| 2. Layers | `Diagrams.Layering.cs` (`Ranks`), `NetworkSimplex.cs` | Network simplex |
| 3. Order in each layer | `Diagrams.Layering.cs` (`Order`) | Weighted median sweeps, exact order for small layers, transposition |
| 4. Places along the layers | `Diagrams.Layering.cs` (`Positions`, `Zones`, `Balance`) | Network simplex on an auxiliary graph, with ports and reweighted bends |
| 5. Lines | `Diagrams.Channels.cs` | Ports on each side, straight runs, corners of decisions, tracks in channels |

The framework of stages 1 to 4 is the layered method of Sugiyama, Tagawa and Toda (1981).

## 1. Breaking cycles

A depth-first search walks the boxes in the order they are written. A link that leads back to a box still being
walked closes a cycle; it is turned round for the layout, so that the graph has no cycles. It is still drawn in its
own direction: such a line is drawn back up the drawing. On a decision it goes in or out by the corner on its side
(stage 4).

## 2. Layers: network simplex

Each box b gets a layer λ(b), a whole number. The layers are chosen so that lines are as short as they can be in
total:

```
minimise    Σ over links u → v of  ω(u, v) · (λ(v) − λ(u))
subject to  λ(v) − λ(u) ≥ 1   for every link u → v
```

where ω(u, v) is the number of lines between the two boxes. This is a linear program whose matrix is totally
unimodular, so it has whole-number solutions. It is solved by the network simplex method of Gansner, Koutsofios, North
and Vo ("A technique for drawing directed graphs", 1993):

1. **A first feasible solution.** Every node starts at 0 and is raised until every constraint holds (a Bellman–Ford
   pass over the constraints). This also allows constraints of any length, even negative ones, which stage 4 needs.
   If some cycle of constraints asks for more than it gives back, no solution exists. The pass finds this when a node
   is raised more than n times, and it says so.
2. **A tight spanning tree.** A tree is grown from edges with no slack. While it does not reach every node, the edge
   with the least slack that leaves the tree is made tight by moving the whole tree by that slack.
3. **Cut values.** Removing a tree edge splits the tree in two. Its cut value is the total weight of the edges from the
   tail's side to the head's side, less the weight of the edges the other way. The values are found in one pass from
   the leaves up: for a node, the sum over its edges of ± their weight (out minus in) is added up over the subtree.
4. **Exchanges.** A tree edge with a negative cut value can be left. The entering edge is a non-tree edge crossing the
   same cut the other way, with the least slack. The edges are swapped, the nodes on one side move by that slack, and
   only the cut values on the tree path between the edge's ends change. The tree is numbered in postorder (`low`,
   `lim`), so whether a node is below an edge is one comparison. After an exchange only the subtree under the lowest
   common ancestor is numbered again.

Each connected part is solved on its own and starts at layer 0. Parallel edges are merged (weights added, the longest
length kept).

## 3. Order in each layer

Long lines are cut into pieces of one layer, joined by points (dummy nodes). Then the order of the boxes and points in
each layer is chosen so that as few lines cross as can be. Finding the least number of crossings is NP-hard even for
two layers (Garey and Johnson, 1983; Eades and Wormald, 1994), so the engine combines several methods:

- **Weighted median sweeps** (Gansner and others, 1993). Going down, each layer is sorted by the median place of each
  node's neighbours in the layer above; going up, by the layer below. For an even number of neighbours the two middle
  places are weighted by how spread out the places are on each side:
  `m = (p[k−1]·(p[n−1] − p[k]) + p[k]·(p[k−1] − p[0])) / ((p[k−1] − p[0]) + (p[n−1] − p[k]))`, with k = n/2.
  A node with no neighbours keeps its place.
- **An exact order for small layers.** When a group of at most 10 nodes is placed against a fixed layer, the order
  with the fewest crossings is found exactly by dynamic programming over subsets, as Held and Karp did for tours
  (1962). With c(u, v) the crossings between the lines of u and of v when u comes before v:
  `f(S) = min over v in S of  f(S − {v}) + Σ c(u, v) for u in S − {v}`, where v is the last of S.
  Ties go to the order nearest the median order.
- **Transposition** (Gansner and others, 1993). Neighbours are swapped wherever that takes crossings away, until no
  swap helps.
- **Counting crossings fast** (Barth, Jünger and Mutzel, "Simple and efficient bilayer cross counting", 2004). The
  lines between two layers are sorted by their upper end, then their lower end. Two lines cross when their lower ends
  are the other way round, so the crossings are the inversions of that sequence. They are counted in an accumulator
  tree in O(|E| log |V|).

The sweeps start from the order the boxes were written in, and again from its mirror image. They stop after 24
sweeps, or 4 sweeps without improvement. The order with the fewest crossings is kept; if two tie, the first one found.
Swim lanes keep their order: nodes only move within their own lane.

## 4. Places along the layers

Each node gets a whole-number place x along its layer:

```
minimise    Σ over lines e = (u, v) of  Ω(e) · ( a·|x(v) − x(u)| + β(e)·d(x(v) − x(u), Z(e)) )
          + Σ over boxes b with two or more boxes on a side of  Ψ·|x(b) − x(m(b))|
subject to  x(b) − x(a) ≥ ρ(a, b)    for neighbours a, b in a layer (a first)
            x(t) − x(f) ≥ δ          for lines by a decision's corners (below)
```

- **ρ(a, b)** is half of each width plus the gap between boxes.
- **Ω(e)** is 1 between two boxes, 2 between a box and a point of a long line, and 8 between two points. So long
  lines run straightest (Gansner and others, 1993).
- **The first term** keeps boxes over each other (a = 1).
- **The second term** counts how far a line is from being straight. A line does not have to meet a box at its middle:
  the router gives each line its own place along the side (a port), in the order of the other ends, and slides it to
  face the other end. So the line is straight when x(v) − x(u) lies in a stretch Z(e), and d is the distance to that
  stretch. Treating the places where lines meet boxes as part of the layout follows Schulze, Spönemann and von
  Hanxleden ("Drawing layered graphs with port constraints", 2014). On a side with n places, the k-th may sit from
  the side's start plus k·g to its end less (n − 1 − k)·g, where g is the room kept between places. A bar (fork or
  join) takes a line anywhere along it; a dot or a ball only at its middle. Bounded stretches are kept 0.15 gap inside
  their ends, so that no line runs along the corner of a box.
- **β(e), the bend weight**, starts at B = 4. A bend costs the same however small its jog, but the cost above grows
  with the jog. So the problem is solved three times, and each time the weight is set from the jog j(e) of the time
  before:
  `β(e) = B·Ω(e)·s / (j(e) + s)`, with s = 0.5 gap.
  This is iteratively reweighted ℓ1 minimisation (Candès, Wakin and Boyd, "Enhancing sparsity by reweighted ℓ1
  minimization", 2008). It moves the answer towards the fewest lines that bend: a line that must bend anyway stops
  pulling boxes off lines that can be straight. With more than 800 variables it is solved once.
- **The third term** draws a box towards the middle one m(b) of the boxes on one side (both middle ones when they are
  even in number), with weight Ψ = 1. Where the lines alone would leave a parent anywhere between its children, it
  sits over the middle.
- **Corners of decisions.** A decision takes lines at its point or by its corners, as UML activity diagrams draw them:
  of three lines on a side, the outer two by the corners; of two, a line back up the drawing by the corner on its
  side, and the other at the point. A line out of a corner turns once when its other end lies beyond the corner by an
  arrowhead's room, so its stretch is open on that side. The router takes a line by a corner only when the level run
  out of the corner meets no box. So for each such line two hard constraints are added: the other end's place lies
  beyond the corner by an arrowhead's room, and the nearest box on that side of the decision lies beyond that place by
  a spacing. If these cannot all be met together, they are dropped and left to the costs.

**Solving.** The whole problem is one network simplex problem on an auxiliary graph (Gansner and others, 1993):

- for each line, a node n_e with edges n_e → u and n_e → v (weight a·Ω, length 0). At the optimum
  x(u) + x(v) − 2·x(n_e) = |x(u) − x(v)|;
- for a line with a stretch, a port p_e held in x(u) + Z(e) (edges u → p_e of length min Z and p_e → u of length
  −max Z) and a node m_e with edges m_e → p_e and m_e → v (weight β·Ω);
- for each middle pair, a node c with edges c → b and c → m(b) (weight Ψ);
- in swim lanes, two more variables per lane for its edges. Each box lies inside them, the lane is at least as wide as
  its name needs, and its width counts in the cost, so that lanes stay narrow.

**Balancing.** The optimum is seldom the only one. A box whose lines pull it equally both ways costs the same anywhere
between them. So each box is then moved within the interval where the cost of its own lines,
c(x) = Σ Ω·(a·|x − x(o)| + β·d(x, x(o) + Z)), is least. The interval is found from the slopes of c between its
corners. Inside it the box goes to the place where fewest of its lines jog, nearest the middle: a small jog looks like
a slip of the pen. The move stays inside the room its neighbours, its lane and the corner constraints leave. Such a
move never raises the total cost.

## 5. Lines

The router (`ChannelRouter`) draws each line in straight pieces across and down:

1. **Places on each side.** The lines on a side get their own places, spread in the order of their other ends so that
   they do not cross at the box. A dot, a ball or a decision takes them at its middle; a bar anywhere along it.
2. **Long lines run at one place.** A long line that steps from side to side runs at one place through all the
   layers it passes, where nothing is in the way. For a decision it keeps the place the layout gave it, beyond the
   corner.
3. **Corners of decisions**, as in stage 4.
4. **Facing places.** Each place slides to sit straight across from the other end of its line, when the two places
   can face each other. Order and the room between places are kept by a least-squares fit under order constraints
   (pool-adjacent-violators, Ayer and others, 1955). A place that can face its other end has a weight of a million
   against 1 for a place that only keeps an even spread, so it is not left a pixel or two short.
5. **No small steps.** A step aside smaller than half the room between places is closed, by moving one end to meet
   the other (or, for a long line, to where it passes the next layer), where that keeps it on its side and in order.
6. **Tracks.** Between two layers, the parts of lines that step across each get a track of their own, in the manner
   of channel routers for chips (Hashimoto and Stevens, 1971). Parts that share a place share a track (a trunk). Where
   two parts overlap, the vertical constraint comes first: a part that comes down at an x where another goes on down
   takes the track above it, else their two runs down would lie on top of each other. Otherwise the part whose lines
   would cross the other's fewer times goes above.

## Constants

| Name | Value | Meaning |
|---|---|---|
| `StraightWeight` (a) | 1 | Weight of a line's length across the layers |
| `BendWeight` (B) | 4 | Weight of a jog at first, against 1 for length |
| `Reweightings` | 2 | Times the bend weights are set again (so three solves) |
| `BendScale` (s) | 0.5 gap | Jog at which a bend weight halves |
| `Centring` (Ψ) | 1 | Pull of a box towards the middle box on its side |
| `ZoneMargin` | 0.15 gap | How far inside its stretch a straight line is kept |
| `RouterSpacing` | 22/70 gap | Room kept from a side's ends and between tracks |
| `RouterPortGap` | 40/70 gap | Room kept between places on a side |
| `RouterEndRoom` | 30/70 gap | Straight run out of a corner (room for an arrowhead) |

The weights were chosen by measuring the benchmark below with each value. When `ZoneMargin` was chosen, values from
0.1 to 0.3 changed the random graphs' bends by less than 3 %.

## How the layout is measured

`tests/ClickTrail.Tests/Uml/UmlLayoutBenchmarkTests.cs` draws every fixture scene and 18 seeded random layered graphs
(10, 20 and 30 boxes, seeds 1 to 6; 30 is the most a diagram scene shows) through the same renderer a video uses. A
random graph gives each box one or two boxes before it leading to it, and about one box in five also leads back up.
It measures:

- **crossings**: pieces of two lines that properly cross;
- **bends**: corners of the lines, after points on a straight run are taken out;
- **length**: the total length of the lines, in average box sizes;
- **fill**: how much of the frame the drawing covers;
- **problems**: the notation and readability rules of `UmlRules` that the drawing breaks. Two of them are about the
  layout itself: *line-along* (two lines on top of each other the opposite ways, or with no box in common) and
  *line-step* (a step aside of less than 8 pixels before the line goes on the same way).

No fixture and no random graph may break a rule. Layouts of 200 boxes are timed on their own and must take less than
10 seconds.

The methods are also proved on their own, against brute force (`LayoutMethodTests`): on hundreds of small problems
made at random, the network simplex method finds the least cost there is and meets every constraint, or says that no
answer exists when none does; the accumulator tree counts the same crossings as comparing every pair of lines; and the
exact one-sided order has no more crossings than any other order of its layer. Each readability rule is shown to catch
a fault put in on purpose (`UmlCheckProofTests`).

To write the table and save every drawing as a picture:

```powershell
$env:CT_UML_BENCH = "$PWD\bench.tsv"; $env:CT_UML_GALLERY = "$PWD\gallery"
dotnet test tests/ClickTrail.Tests/ClickTrail.Tests.csproj --filter "FullyQualifiedName~UmlLayoutBenchmarkTests|FullyQualifiedName~UmlFixtureTests"
```

## Results

Measured on 2026-12-20. The old engine is commit 564e800 (layers by longest path, barycenter sweeps, and places by
isotonic regression), run with the same benchmark and the same rules copied into it.

| Measure | Old engine | This engine |
|---|---|---|
| Random graphs: bends | 856 | 412 (52 % fewer) |
| Random graphs: crossings | 75 | 76 |
| Random graphs: line length | 1324 | 1290 (3 % shorter) |
| Random graphs: rules broken | 60 (57 small steps, 3 lines on top of each other) | 0 |
| Fixtures: bends | 39 | 24 (38 % fewer) |
| Fixtures: crossings | 0 | 0 |
| Fixtures: line length | 142.2 | 133.0 (6 % shorter) |
| Fixtures: rules broken | 1 (a small step) | 0 |
| Layout of 200 boxes | 460 to 1131 ms | 507 to 820 ms |

By size of the random graphs (6 graphs each):

| Boxes | Bends, old | Bends, new | Crossings, old | Crossings, new |
|---|---|---|---|---|
| 10 | 108 | 56 | 4 | 5 |
| 20 | 298 | 146 | 24 | 26 |
| 30 | 450 | 210 | 47 | 45 |

The gain is in bends, and in lines that no longer slip or lie on top of each other. Crossings are about the same: on
graphs this small the old sweeps were already near the fewest. Where two lines used to lie on top of each other, there
is now one clean crossing instead, which counts as one more. Times vary up to two-fold from run to run on the same
machine; both engines are far inside the 10-second limit.
