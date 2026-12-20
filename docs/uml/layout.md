# How ClickTrail lays out a diagram

This page explains the layout engine: how it decides where each box goes and how each line runs. Each stage uses a
method from the research on drawing graphs. The page gives the formula each stage solves, the paper the method comes
from, the constants ClickTrail uses, and how the result is measured. Papers are named by their authors and year.

The code is in `src/ClickTrail.Core/Video`:

| Stage | File | Method |
|---|---|---|
| 1. Break cycles | `Diagrams.cs` | Depth-first search; lines that lead back are turned round |
| 2. Layers | `Diagrams.Layering.cs` (`Ranks`), `NetworkSimplex.cs` | Network simplex |
| 3. Order in each layer | `Diagrams.Layering.cs` (`Order`), `Diagrams.Search.cs` (`Searched`) | Weighted median sweeps, exact order for small layers, transposition, iterated local search |
| 4. Places along the layers | `Diagrams.Layering.cs` (`Positions`, `Zones`, `Balance`) | Network simplex on an auxiliary graph, with ports and reweighted bends |
| 5. Lines | `Diagrams.Channels.cs` | Ports on each side, straight runs, corners of decisions, tracks in channels |
| Parts | `Diagrams.Parts.cs` (`InParts`) | Divide and conquer: each part laid out alone, the parts packed in shelves |
| Graphs without layers | `Structures.Stress.cs`, `Structures.Graphs.cs` (`GraphLayout`) | Stress majorization, then nodes moved to take crossings away |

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
2. **A tight spanning tree, by merging trees.** First every node joins a tree of edges with no slack. Then, smallest
   tree first, a tree moves by the least slack of its edges to the other trees. That makes the edge tight, and the tree
   joins the one at the edge's other end. A tree that moves is never larger than the one it joins, so a node moves at
   most log₂ n times: O(m log n) in all. Growing one tree and moving all of it each time, as in the paper, is O(n·m).
   (Joining the smaller to the larger is union by size, from the disjoint-set forests of Galler and Fischer, 1964.)
3. **Cut values.** Removing a tree edge splits the tree in two. Its cut value is the total weight of the edges from the
   tail's side to the head's side, less the weight of the edges the other way. The values are found in one pass from
   the leaves up: for a node, the sum over its edges of ± their weight (out minus in) is added up over the subtree.
4. **Exchanges.** A tree edge with a negative cut value can be left. The entering edge is a non-tree edge crossing the
   same cut the other way, with the least slack. The edges are swapped, and the nodes on the smaller side move by that
   slack (only differences of ranks count, so either side may move). The smaller side is found by walking both sides
   of the cut along the tree, a node each in turn, until one walk ends: at most twice its size. Every edge across the
   cut has one end on it, so the entering edge is found from it too. Only the cut values on the tree path that the
   entering edge closes change. That path is found by climbing the parent links from both its ends, a step each in
   turn, until they meet. Then the parent links from the entering edge's end up to the leaving edge turn round. The
   paper numbers the tree in postorder instead, and numbers the subtree under the meeting point again after each
   exchange. On a layout of 800 boxes, that numbering took three quarters of the time.
5. **A warm start.** The solver can start from any ranks; ranks too low to meet the constraints are raised first.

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

**Iterated local search** (`Diagrams.Search.cs`, `Searched`; Lourenço, Martin and Stützle, "Iterated local search",
2003). Sweeps stop at an order that no single sweep or swap improves, though a better one may lie past a few changes.
So, where crossings are left, the best order so far is shaken: one to four times, two nodes of the same lane in a
layer, picked at random, change places. Then one sweep down, one sweep up and transposition improve it. It replaces
the best only when it has fewer crossings. It makes 64 tries. The shaking uses a fixed seed, never the clock, so a
diagram always comes out the same.

The search helps most where the sweeps leave a few crossings on a small or middle-sized graph. On random layered
graphs, five of each size, it took away this share of the crossings the sweeps left (size counts nodes, points and
lines):

| Size | Crossings: sweeps → search | Fewer | Sweeps | Search |
|---|---|---|---|---|
| 104 | 55 → 43 | 22 % | 4 ms | 21 ms |
| 237 | 385 → 366 | 5 % | 14 ms | 121 ms |
| 481 | 1440 → 1362 | 5 % | 25 ms | 121 ms |
| 1110 | 6388 → 6259 | 2 % | 20 ms | 70 ms |
| 2170 | 17373 → 17373 | 0 % | 55 ms | 151 ms |
| 4407 | 63266 → 63266 | 0 % | 121 ms | 328 ms |

So graphs larger than 1500 are not searched: there the search only took time. A scene shows up to 30 boxes, so in a
video the search is always used; on the benchmark's largest random graph of 30 boxes it added about 60 ms.

A genetic search was tried first and measured against it with the same work. It kept a population of 8 orders, chose
parents by tournament, took each layer's order from one parent or the other, and shook and improved each child the
same way: a memetic algorithm (Moscato, 1989), after the evolutionary layering of Utech, Branke, Schmeck and Eades
(1998). Crossings left on 300 random layered graphs, counted on the layers, and drawn on the benchmark's 18 random
graphs:

| Method | 300 graphs: crossings | Benchmark: crossings | Benchmark: bends |
|---|---|---|---|
| Sweeps alone | 7128 | 76 | 410 |
| Genetic search, as first written | 5886 | 51 | 386 |
| Genetic search, every child shaken | 5639 | | |
| The same, no layers from two parents | 5626 | | |
| Iterated search, ties taken too | 5580 | 43 | 426 |
| **Iterated search, only fewer crossings (used)** | 5676 | 46 | 396 |

Taking layers from two parents added nothing that shaking and improving did not already give, so the simpler search
is used. Taking ties too finds a few more crossings away but drifts from the sweeps' order, whose lines run
straightest, and adds 30 bends. Fewer crossings matter most to readers, then fewer bends (Purchase, "Which aesthetic
has the greatest effect on human understanding?", 1997). The search used has the best balance of the two.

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
  pulling boxes off lines that can be straight. Each round starts from the last round's answer (step 5 of stage 2):
  the constraints are the same and only the weights changed, so the later rounds cost little.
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

## Diagrams in parts, and large diagrams

**Divide and conquer** (`Diagrams.Parts.cs`, `InParts`). Boxes not joined by lines, such as classes with no
relationships, form separate parts. Each part is laid out on its own by stages 1 to 4, so the boxes of one part are
never mixed in among another's, and the exact methods stay fast because each part is small. The parts are then packed
in shelves, in the order they are written. A shelf holds parts side by side across the layers, and its layers line up,
each as thick as its thickest box in any of its parts, so the router's channels hold for every part. Shelves follow one
another down the layers. For a space of shape A (its width over its height), a way of breaking the parts into shelves
S₁ … S_k gives a drawing of width W and height H:

```
W = max over i of ( Σ widths of the parts in Sᵢ + gaps between them )
H = Σ over i of depth(Sᵢ) + gaps between the shelves
s = min( A / W , 1 / H )        the scale the drawing can have in the space
```

(W and H swap when the layers run across.) Each k from 1 to the number of parts is tried, filling shelves in order up
to the total width over k. The breaking with the largest s is kept, the fewest shelves on a tie. A part with a line
that goes round the outside of its layers takes a shelf of its own, so that nothing beside it is in the way. Packing is
used where the renderer lays out free boxes. It is not used in swim lanes, whose lanes fix where boxes go. It is not
used for the use cases in a subject either: they stay in one column, so that a straight line from an actor never
passes over another case.

How much of the frame the drawing fills (the benchmark's `fill`), with parts laid out together as one graph and then
with packing:

| Diagram | Fill, as one graph | Fill, packed |
|---|---|---|
| 12 lone boxes | 0.04 (one row of tiny boxes) | 0.39 (4 × 3) |
| 8 lone boxes | 0.05 | 0.23 (4 × 2) |
| 6 lone boxes | 0.07 | 0.17 (3 × 2) |
| 2 parts of 8 boxes | 0.38 | 0.42 |
| 3 parts of 6 boxes | 0.42 | 0.48 |
| 4 parts of 5 boxes | 0.59 | 0.59 (one row is already best) |

**Large diagrams.** A scene shows at most 30 boxes, so that each can be read; larger diagrams are split over scenes.
The engine itself is timed up to 800 boxes on random layered graphs, laid out alone. The solver's merging of trees and
its walks on the smaller side (stage 2) make each solve of stage 4 about three times faster. The walks change no
exchange, but the merged first tree can end at another optimum when several cost the same. Large graphs now also get
the two reweighting rounds, which the warm start makes cheap (at 800 boxes, 1616 more exchanges and about 0.1 s).
Before, graphs with more than 800 variables in stage 4 were solved once. Together these changed the benchmark a little:
one random graph lost 2 bends, three others' lines changed length by under 0.5 %, and the fixtures did not change. In
one swim-lane scene the end dot moved to the end of the stretch where the line from the box above it stays straight,
which makes the other line into it 35 pixels shorter.

| Boxes | Before | Now, with the two extra rounds |
|---|---|---|
| 200 | 448 ms | 296 ms |
| 400 | 1212 ms | 547 ms |
| 800 | 5534 ms | 2320 ms |

The search for fewer crossings of stage 3 then added time where it runs: the 200-box graph of seed 1 took 630 to 800 ms
in two runs alone. The 200-box graphs of seeds 1 to 3 kept 112 of 112 crossings, 194 of 213 and 140 of 162. Graphs of
400 boxes and more are over the search's size limit and are not searched, so their times did not change.

At 800 boxes about three quarters of the time left is in stage 4, and stages 1 to 4 run up to three times. (A line back
up goes round the outside only when both its boxes are at an edge of their layers, which is known only after a
layout.)

## Graphs without layers

The graphs of a data-structure scene (searches, shortest paths, spanning trees) have no direction to lay in layers:
up to 12 nodes joined by up to 24 edges, drawn as circles and straight lines. They are laid out in three steps.

**1. Least stress** (`Stressed`; Gansner, Koren and North, "Graph drawing by stress majorization", 2004). With d_ij
the number of edges on the shortest path from i to j, a good drawing puts each pair that far apart. The stress of
Kamada and Kawai (1989) measures how far it misses:

```
stress(X) = Σ over pairs i < j of  w_ij (‖X_i − X_j‖ − d_ij)²,   w_ij = d_ij⁻²
```

Majorization lowers it by moving each node in turn to the point that minimises a bound on the stress that touches the
present layout:

```
X_i ← Σ_j w_ij (X_j + d_ij (X_i − X_j) / ‖X_i − X_j‖) / Σ_j w_ij
```

The stress never rises from one round to the next; the rounds stop when it falls by less than a millionth. Nodes in
different parts are put one more than the longest path apart, so that the parts sit near each other. Each layout is
turned so that its long direction is across (by its principal axis), as the frame is wider than high.

**2. Several starts.** Stress has many local minima, so it starts from the nodes round a ring in three orders (as
written, breadth-first and depth-first from the start of the walk), and from classical scaling (Torgerson, 1952):

```
B = −½ J D² J,   J = I − 11ᵀ/n,   X = [√λ₁ v₁, √λ₂ v₂]
```

with D² the squared path lengths and λ, v the two largest eigenvalues of B and their eigenvectors, found by power
iteration with deflation. Where all the path lengths can be drawn in a plane, as on a path, classical scaling draws
them exactly. The three spring layouts of the earlier method are kept as starts too.

**3. Nodes moved to take crossings away** (`Untangled`; vertex movement, after Radermacher, Reichard, Rutter and
Wagner, "Geometric heuristics for rectilinear crossing minimization", 2018). In the space the graph is drawn in,
1.6 across and 1 high, each node whose edges cross others, pass close to a node, or meet another edge at less than 20°
tries every point of a 33 × 21 grid. It goes to the point of least energy, if that is less than where it is. The
energy is in the manner of Davidson and Harel ("Drawing graphs nicely using simulated annealing", 1996):

```
E(v) = 10 × crossings of its edges
     + 15 × edges passing within 0.1 of a node (its own edges past other nodes, and other edges past it)
     +  5 × pairs of edges less than 20° apart, at v or at the other ends of its edges
     + Σ_j (‖q − X_j‖ − L d_vj)² / (L d_vj)²          its own stress, with L the mean edge length
```

An edge passing over a node misleads more than a crossing. Two edges at a narrow angle can still be followed to their
ends. A point closer than 0.2 to another node is not taken, so that the nodes keep their full size. The rounds stop
when no node moves, or after six. To save time, a point's stress is worked out first, and its crossings are counted
only until the energy passes the best point found so far; this changes no result.

Each start is scored as it is and after its nodes are moved, by the same costs over the whole drawing less the
distance between the nearest two nodes, and the cheapest wins. Every step is fixed, with no random numbers, so a graph
is always drawn the same way.

On 35 graphs of the shapes lessons use (random connected graphs, trees, rings with and without chords, grids, wheels,
K5, K3,3, a graph in three parts and a weighted lesson graph), measured as drawn (`GraphLayoutTests`):

| Measure | Spring layouts from three starts | This layout |
|---|---|---|
| Crossings | 39 | 13 |
| Edges passing close to a node | 9 | 1 |
| Pairs of edges at less than 20° | 15 | 3 |
| Nearest two nodes (mean / least) | 0.395 / 0.180 | 0.419 / 0.235 |
| K5 and K3,3 (each needs one crossing) | 5 and 3 | 1 and 1 |
| Time for a graph | about 2 ms | up to 156 ms |

The weight for narrow angles was chosen by measuring. At 20° and the cost of a crossing (10) or more, almost no narrow
angles were left (2 or 0), but 21 or 23 crossings came back, and K5 had 3 or 5. Counted at 15° instead, 30 or 31
pairs stayed under 20°. The stress and spring starts alone, without moving nodes, gave 35 crossings: moving nodes does
most of the work. Before nodes were moved, more random starts (up to 32) took away only one crossing more.

**Weight tags** (`Structures.Tags.cs`, `TagPlaces`). A weight sits in a small tag on its edge. In the middle it can
land on a crossing, where it could belong to either edge: with a square and both its diagonals, the two diagonals'
tags fell on the same spot and one hid the other. As Kakoulis and Tollis place edge labels ("A unified approach to
automatic label placement", 2003), each tag has a few places along its own edge, from 0.3 to 0.7 of the way, middle
first. It takes the one of least energy, one tag at a time and then once more each with the others in place:

```
E = 10 × other edges under it + 20 × nodes and other tags it touches + 4 × |u − ½|
```

On the 35 graphs given weights, and the square with its diagonals, tags in the middle had 2 on other tags, 1 on a
node and 5 edges under them; placed, none of each.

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

No fixture and no random graph may break a rule. Six diagrams in parts (from 2 parts of 8 boxes to 12 lone boxes)
must break no rule either, and no two of their boxes may overlap. Layouts of 200 boxes must take less than 10 seconds,
and one of 800 boxes less than 30 (`UmlLayoutSpeedTests`, in the same file, which runs alone so that other tests do not
slow it).

The methods are also proved on their own, against brute force (`LayoutMethodTests`):

- on hundreds of small problems made at random, the network simplex method finds the least cost there is and meets
  every constraint, or says that no answer exists when none does. Problems of five nodes and up to twelve edges make it
  merge many first trees and walk both sides of a cut;
- on problems of 5 to 60 nodes, it reaches the same cost from a cold start, from random ranks (most of them not
  feasible) and from its own answer;
- the accumulator tree counts the same crossings as comparing every pair of lines;
- the exact one-sided order has no more crossings than any other order of its layer;
- for graphs without layers, classical scaling draws a path with every distance exactly its path length, and stress
  majorization never ends with more stress than it began with, and ends where moving any one node a little gives no
  less (`GraphLayoutTests`);
- the search for fewer crossings never returns more than it was given, keeps every box in its layer and the lanes in
  order, finds fewer on some graphs, and gives the same order twice for the same graph (`OrderSearchTests`);
- parts packed together keep the places along the layers and the layers that each has when laid out alone, every box
  inside the drawing, none on another, and each in the band the router is told.

The solver's proofs were checked by putting faults in on purpose: moving the smaller side the wrong way, or a first tree
the wrong way, makes three of them fail. The search's proof fails when the search keeps every try, shakes boxes across
lanes, or takes its seed from the clock. The graph proofs fail when classical scaling has the wrong sign, when the
stress step goes the wrong way, or when no node is moved. Each readability rule is shown to catch a fault put in on
purpose (`UmlCheckProofTests`).

To write the table and save every drawing as a picture:

```powershell
$env:CT_UML_BENCH = "$PWD\bench.tsv"; $env:CT_UML_GALLERY = "$PWD\gallery"
dotnet test tests/ClickTrail.Tests/ClickTrail.Tests.csproj --filter "FullyQualifiedName~UmlLayoutBenchmarkTests|FullyQualifiedName~UmlLayoutSpeedTests|FullyQualifiedName~UmlFixtureTests"
```

## Results

Measured on 2026-12-20. The old engine is commit 564e800 (layers by longest path, barycenter sweeps, and places by
isotonic regression), run with the same benchmark and the same rules copied into it.

| Measure | Old engine | This engine |
|---|---|---|
| Random graphs: bends | 856 | 396 (54 % fewer) |
| Random graphs: crossings | 75 | 46 (39 % fewer) |
| Random graphs: line length | 1324 | 1245 (6 % shorter) |
| Random graphs: rules broken | 60 (57 small steps, 3 lines on top of each other) | 0 |
| Fixtures: bends | 39 | 24 (38 % fewer) |
| Fixtures: crossings | 0 | 0 |
| Fixtures: line length | 142.2 | 133.0 (6 % shorter) |
| Fixtures: rules broken | 1 (a small step) | 0 |
| Layout of 200 boxes | 460 to 1131 ms | 728 to 2011 ms, beside other tests (the search adds a few hundred ms) |

By size of the random graphs (6 graphs each):

| Boxes | Bends, old | Bends, new | Crossings, old | Crossings, new |
|---|---|---|---|---|
| 10 | 108 | 52 | 4 | 2 |
| 20 | 298 | 138 | 24 | 12 |
| 30 | 450 | 206 | 47 | 32 |

The gain is in bends, in crossings, and in lines that no longer slip or lie on top of each other. Before the search of
stage 3 was added, crossings were about the same as the old engine's (76 against 75): where two lines used to lie on
top of each other, there is now one clean crossing instead, which counts as one more. The search then took away 30 of
the 76. Times vary up to two-fold from run to run on the same machine; both engines are far inside the 10-second limit.
