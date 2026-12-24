using ClickTrail.Core.Video;

namespace ClickTrail.Export.Ai;

/// <summary>The page about people in a 3D scene: who they are, what they do, and how they are told to.</summary>
public static partial class GuideTopics
{
    private static string Characters3D() => $$"""
        # People in a 3D scene

        "characters" of a scene of the kind "solid" stand among its shapes. The steps say what they do. ClickTrail works out the rest: where the
        feet go, how the body leans to help a hand, where the eyes look, how the mouth moves with the voice.

        ## A first scene

        ```json
        { "kind": "solid", "title": "At the post office", "narration": "Hello Tom. Here is your parcel. Thank you, says Tom, and waves.",
          "solid": { "characters": { "ann": { "label": "Ann" }, "tom": { "rig": "sample:kid", "label": "Tom" } },
                     "shapes": [ { "shape": "box", "name": "parcel", "size": [0.3, 0.2, 0.2], "at": [-0.5, -0.4, 0.1], "material": "paper" } ],
                     "steps": [ { "do": "hold", "prop": "parcel" }, { "do": "give", "prop": "parcel", "target": "tom" }, { "who": "tom", "do": "wave", "at": "waves" } ] } }
        ```

        "who" is the first character when it is not given. A step begins when the one before it is done; "together": true begins with it, and "at"
        begins at a word. One unit is a metre: a grown person is 1.73 tall ("size"), a child 1.22.

        ## Who they are

        "rig" is "sample:grown" (the usual), "sample:kid", "sample:dog", or a model of your own with a skeleton and a skin (.glb, .gltf). Samples take
        "hair" (short, bob, curly, bun, long, ponytail, pigtails, none), "wears" and "colours" by slot: skin, hair, shirt, trousers, shoes, soles, eyes,
        and the name of what is worn. "at": [x, y] is where one stands,
        "view" how it is turned to the viewer (front, three-quarter, side, back), "facing" whom it is turned to, "feel" its mood, "holding" a
        shape it has in its hand from the start, "label" its name over its head.
        The joints of a model are known by their usual names, in several spellings. Where they have names of their own, say which is which:
        "joints": { "forearmL": "arm_lower_l" }. ClickTrail names the ones it does not find. A model that is no person (a lamp, a robot on wheels)
        can walk, turn and jump as a whole, take a pose of its joints and play its own movements.

        ## What they do

        - Going: walk and run ("to": [x, y] or a name, "through": places on the way), turn ("facing" or "view"), jump ("to", "height"), sit
          ("target": a shape that is as high as a seat; without one it sits on the ground), stand. The steps fit the way, and a foot that stands does not slide.
        - Hands: reach, point, hold ("prop": a shape), put ("to" a place or a shape), give ("target": who), let-go, wave, open, beat, shrug, thumbs, clap.
          "hand" is left, right or both, its own. What is large is held with both. A prop is let go of when it is put down.
        - Looking: look ("target": a character, a shape, or a place on it: "tom left hand"), or a "point": [x, y, z].
        - Feeling: feel ("feel": "happy", or "mix": { "happy": 0.6, "surprised": 0.4 }), nod, shake-head, blink, wink, brows.
        - Speaking: say ("target": to whom, "until": the last word). Without it the first character says all the words. "talks": false keeps a mouth shut.
        - Whole poses: pose ({{string.Join(", ", Characters3DPoses)}}), or one of the character's own "poses": each bone is turned by
          degrees. "mirror" swaps left and right.
        - colours (new ones, faded in), and wait.

        They can do several things at once: a nod or a wave goes on top of a walk.

        ```json
        { "kind": "solid", "title": "Come here", "narration": "Ann comes over, nods on the way, and sits down.",
          "solid": { "characters": { "ann": { "at": [-1.6, 0.3], "poses": { "salute": { "upperArmR": [70, 60], "forearmR": 130 } } } },
                     "shapes": [ { "shape": "box", "name": "seat", "size": [0.5, 0.5, 0.44], "at": [1, 0, 0.22], "material": "wood" } ],
                     "steps": [ { "do": "walk", "to": [0, -0.3] }, { "together": true, "do": "nod", "at": "nods" }, { "do": "pose", "pose": "salute" }, { "do": "sit", "target": "seat" } ] } }
        ```

        ## Hands and feet that reach a place

        { "do": "reach", "target": "seat top" } or "point": [0.3, -0.5, 1.8]: the whole body helps. It bends, turns, crouches or stands on its
        toes, and its weight stays over its feet. "elbow" (out, in, down, up, back) says which way the elbow points. "foot": "left" or "right" reaches with a
        foot: it steps on what is flat ("knee": out, in, front). A hand that reached something stays there while the body moves on: use "let-go" to take it away.

        ## Faces

        "feel" is a whole mood. Single shapes are mixed in by hand: { "do": "face", "shapes": { "smile": 0.6, "wide": 0.3 } } (open, wide, round, smile,
        sad, press, tuck, tongue; 0 to 1; a model has its own, by their names). They stay until they are given again. { "do": "mouth", "mouth": "o" } holds one sound.

        ## What moves of itself

        "wears": ["cape"], ["scarf"], ["skirt"] or ["wings"], several at once too. Cloth and hair ("ponytail", "pigtails") hang by their weight, swing with what one
        does, and lie on the body and on a seat: nothing is to be told. Wings are beaten with { "do": "flap" }. Of a model of your own, name the joints that are to
        swing: "swings": ["tail", "earL"]. All of it is worked out from the start of the scene, so a frame is the same however often it is drawn.

        A shape can be soft too: "soft": 0.6 on a cube, box, sphere, cylinder, cone, torus … (0 is stiff, 1 is like jelly). Its foot goes where the scene puts it, the rest swings
        after it; it sags by its weight and flattens where it lands on the ground or on a box: { "shift": { "ball": [0, 0, -1.2] }, "ease": "in", "seconds": 0.5 }. Give it 2 seconds to come to rest.

        ```json
        { "kind": "solid", "title": "What gives, and what does not", "narration": "The jelly swings when it stops. The ball flattens when it lands.",
          "solid": { "shapes": [ { "shape": "box", "name": "jelly", "size": [0.9, 0.9, 0.7], "soft": 0.8, "color": "#D9534F", "at": [-1.8, 0] }, { "shape": "sphere", "name": "ball", "size": 0.4, "soft": 0.6, "at": [1, 0, 1.6] } ],
                     "steps": [ { "move": { "jelly": [-0.6, 0] }, "seconds": 0.7 }, { "shift": { "ball": [0, 0, -1.2] }, "ease": "in", "seconds": 0.5 } ] } }
        ```

        ## A fall

        { "do": "fall", "to": "left" }: to the front (the usual), back, left or right. How it falls, its weight tells; its hands try to catch it. It lies there until it has
        something else to do: then it turns to its side if it must, sits up and stands. { "do": "sit" } only sits up. Give a fall 3 seconds, and 4 more to get up.

        ## Two together

        "target" is the other character. They go to each other and turn to each other first, and their hands meet.
        - { "do": "shake-hands", "target": "ben" }.
        - { "do": "dance", "target": "ben", "seconds": 8 }: a slow waltz. The one who is told leads. With a child it is danced hand in hand.
        - { "do": "lift", "target": "tom", "seconds": 2 }: a grown one takes a child under the arms, lifts it up and sets it down again.

        ```json
        { "kind": "solid", "title": "Old friends", "narration": "They shake hands. And then they dance.",
          "solid": { "characters": { "ann": { "hair": "ponytail", "wears": [ "skirt" ], "at": [0.6, 0] }, "ben": { "at": [-0.7, 0], "colours": { "shirt": "#C2574B" } } },
                     "steps": [ { "who": "ben", "do": "shake-hands", "target": "ann" }, { "who": "ben", "do": "dance", "target": "ann", "seconds": 7 } ] } }
        ```

        ## A dog

        "rig": "sample:dog" is 0.55 high at its shoulders. It does: {{string.Join(", ", BeastActs)}}. Its colours: coat, ears, nose, eyes, collar, tongue.
        "run" is a trot. It has no hands: what a hand does is told as a problem.

        ```json
        { "kind": "solid", "title": "Out with the dog", "narration": "They go for a walk. Then the dog sits down, and wags its tail.",
          "solid": { "characters": { "ann": { "at": [-1.5, 0.4], "wears": [ "scarf" ] }, "rex": { "rig": "sample:dog", "at": [-1.2, -0.5], "facing": "right" } },
                     "steps": [ { "do": "walk", "to": [0.3, 0.4] }, { "together": true, "who": "rex", "do": "walk", "to": [0.7, -0.5] }, { "who": "rex", "do": "sit" }, { "who": "rex", "do": "wag" }, { "do": "look", "target": "rex" } ] } }
        ```

        ## Recorded movements

        { "do": "motion", "file": "dance.bvh" }: a file of a recorded body (.bvh), or a movement of a .glb or .gltf file ("motion": its name). It is taken
        up by a character of any size. What shakes in it is smoothed, and feet that stand are kept from sliding. "to" is where it ends, "seconds" how long it takes,
        "speed" how fast it goes. "sample:dance" and "sample:stretch" need no file.

        ```json
        { "kind": "solid", "title": "A short break", "narration": "Stand up, and stretch. Then dance a little.",
          "solid": { "characters": { "ann": { "hair": "bun", "view": "front" } }, "steps": [ { "do": "motion", "file": "sample:stretch" }, { "do": "motion", "file": "sample:dance", "seconds": 6 } ] } }
        ```

        ## What is checked

        ClickTrail video check says what cannot be done, and what to write instead: a seat that is too high, a shape that is too large to carry, a
        name that is not there. What can be done only in part is a note: a place that a hand does not quite reach, a walk that would have to be too fast.
        """;

    private static readonly string[] BeastActs = { "walk", "run", "turn", "jump", "sit", "lie", "stand", "look", "wag", "nod", "say" };
    private static readonly string[] Characters3DPoses = { "stand", "hips", "cross", "think", "wave", "point", "open", "shrug", "thumbs", "cheer", "bow", "behind" };
}
