namespace ClickTrail.Export.Ai;

/// <summary>The page about filmed clips: what is put right in them.</summary>
public static partial class GuideTopics
{
    private static string Filmed() => """
        # Filmed clips put right

        "repair" on an image element with a clip puts the clip right. It is all worked out on this computer, once for each clip, and kept.

        ```json
        { "kind": "card", "title": "A walk through the town", "seconds": 6,
          "elements": [ { "type": "image", "clip": "walk.mp4", "style": "full", "repair": "steady clean" } ] }
        ```

        Words are enough for the most common things, one or several:

        - steady: a shaky shot becomes a calm one; a turn of the camera that was meant stays. stand: as still as on a stand, when the camera
          hardly went anywhere. clean: grain (noise) goes, and what moves stays sharp. even: light that jumps from picture to picture is made even.

        "video check" says what each costs and what is doubtful: how much is cut off at the edges, when only a part of a shake could be taken out,
        when something was lost, and what changes nothing and can be left out. Look at a few frames (video frames) before you render.

        ## In full: repair { steady, crop, clean, even, lens, remove, sky }

        - steady: 0 to 1, 0.5 is usual, 1 floats slowly; or "stand". Steadying moves the picture, so its edges are cut off and it is shown a little
          larger. crop is the most that may be cut off, 0.2 of the width and height as usual; with less, more of the shake stays.
        - clean: 0 to 1. More compares more pictures and takes longer. Very dark clips gain most.
        - even: 0 to 1; lamps that flicker in bands are made even too. A light that really goes on or off slowly stays.
        - lens: lines bent by a wide lens made straight. A number: 0.2 when they bulge outwards, below 0 when they bend inwards. Or name lines that
          are straight in truth, a wall, a door, where the floor begins, with three or more places on each; the bend is worked out from them.

        ```json
        { "kind": "card", "title": "The hall", "elements": [ { "type": "image", "clip": "hall.mp4", "style": "full",
          "repair": { "lens": { "lines": [ [[0.05, 0.85], [0.5, 0.93], [0.95, 0.86]], [[0.92, 0.1], [0.95, 0.5], [0.92, 0.9]] ] } } } ] }
        ```

        ## Something painted out

        remove: a box round it, [x, y, width, height] in shares of the clip's picture, its shadow too. It is followed as it moves and as the camera
        moves. What is behind it is taken from the moments at which that is seen, and filled in from what is round it where it never is.

        ```json
        { "kind": "card", "title": "The street", "elements": [ { "type": "image", "clip": "street.mp4", "style": "full",
          "repair": { "steady": true, "remove": { "box": [0.42, 0.5, 0.12, 0.2], "at": 1.5 } } } ] }
        ```

        - at: the second of the clip at which the box fits (where the clip starts to play, without one). from, until: only this part of the clip.
        - follow: false for what stays at one place of the picture: a date, a mark in a corner, dirt on the lens.
        - also [{ at, box }]: its box at other moments, when it changes its size, or when "video check" says that it was lost.
        - Several things: "remove": [ { … }, { … } ]. Best is something small in front of something that is seen before or after. What moves
          behind it (leaves, water, people) stands still there; a large thing that never moves away leaves a made-up place, so look at it.

        ## Another sky

        sky: a picture or a clip of a sky, or colours from top to bottom. The sky of the clip is found by itself, cut along roofs, trees and what
        flies past; the new one moves as the camera turns, and the rest takes on some of its light.

        ```json
        { "kind": "card", "title": "Evening", "elements": [ { "type": "image", "clip": "town.mp4", "style": "full",
          "repair": { "sky": { "image": "sunset.jpg", "light": 0.7, "drift": 0.004 } } } ] }
        ```

        "sky": "sunset.jpg" is enough; "sky": ["#1E3A8A", "#7C9BD6", "#FDBA74"] is a sky of three colours.

        - light: how much of the new light the rest takes on, 0 to 1. drift: the sky moves by itself, in widths a second. zoom: 2 shows half of it.
        - keep [[x, y]]: places that are sky and were left as they were. drop [[x, y]]: places taken for sky that are not (a lake, a white wall).
          "at" is the second of the clip in which they are seen. A dark night sky, or snow under a white sky, often needs them.

        ## Something laid on a wall, a sign, a screen or the floor

        "track" with corners lays text, a picture, a shape or another clip flat on a surface in the clip. The surface is followed from picture to
        picture: moved, turned, tilted, nearer and farther. What lies on it is hidden while the surface is covered or outside the picture.

        ```json
        { "kind": "card", "title": "The shop", "elements": [
          { "id": "street", "type": "image", "clip": "street.mp4", "style": "full" },
          { "type": "text", "text": "Open until 8", "track": { "on": "street", "at": 1.5,
            "corners": [[0.41, 0.2], [0.63, 0.24], [0.63, 0.47], [0.41, 0.45]] } } ] }
        ```

        - corners: the four corners of the surface, clockwise from its upper left one, [x, y] in shares of the clip's picture; at: the second of the
          clip in which they fit (where the clip starts to play, without one). Take a moment at which it is seen large and whole.
        - box [x, y, width, height] in place of corners: for a thing seen straight on or far away. It is moved, turned and sized, never tilted.
        - The element's own x, y, width and height are then shares of the surface; 0.5, 0.5 is its middle. Without a width, a picture, a clip or a
          plain area ("shape" "rect") covers the surface, and everything else is as large as fits: "size": 0.5 makes it half as large.
        - Letters are dark or light, whichever reads there. "blend": "multiply" lets the marks of the wall show through, as paint does.
        - Mark the whole wall and place several things on it, each with the same track. A plain surface is followed by its edges, or by what is
          round it. What passes in front of the surface is covered by what lies on it.

        ## A drawn character moved by your own face

        Film yourself, or save the camera's film of a recording, and give it to a character of a stage or to the 3D presenter: its head moves,
        turns, tilts and nods as yours does, its eyes shut, its brows rise and its mouth opens. Nothing of the film is shown, and all of it is
        worked out on this computer; nothing is sent away. The video editor can film you for it ("Film your face...", Ctrl+Shift+F): the character
        follows while you move, and the film is kept beside the video: "face": { "clip": "lesson faces/face-1.mp4", "from": 3.4 }.

        ```json
        { "kind": "stage", "seconds": 8, "stage": {
          "backdrop": "sample:room",
          "characters": { "maya": { "rig": "sample:grown", "x": 0.5, "size": 0.8, "face": "me.mp4" } },
          "steps": [ { "at": 5, "who": "maya", "do": "wave" } ] } }
        ```

        - For the presenter: "presenter": { "style": "mascot", "face": "me.mp4" }.
        - In full: "face": { "clip": "me.mp4", "start": 2, "from": 12, "strength": 1.3, "only": ["head", "eyes"] }. start: when the film begins, in
          seconds of the scene (for the presenter, of the video); from: where in the film to begin; strength: 1.5 moves half as much again;
          only: what follows the film ("head", "eyes", "brows", "mouth"); the rest moves as it always does, so that the mouth can go with the voice.
        - Film one person from the shoulders up, in even light from the front, looking into the camera most of the time: how you usually look and
          hold your head is taken for looking straight ahead. Where the face is not seen, the character moves as it would without the film.
        - The film has no sound here. To hear yourself, give the same recording as the scene's own voice ("narrationFile": "me.mp4"), and let
          both begin together.
        - box [x, y, width, height] says where the face is, in shares of the film's picture, from the hairline to the chin and from ear to ear;
          "at" is the second of the film in which it is there. Give both when the check says that no face was found, or when somebody else in the
          picture is followed.
        - Art of your own ("art" with "parts") moves its head, and changes its mouths when it has some.
        - So far this has been tested with drawn faces only: look at a few frames (video frames) before you render.

        ## Good to know

        - "repair" works for clips in letters ("textFill", "titleFill") and for the signer too. fix (page "colour") changes colours and sharpness, and
          comes after it. An element that tracks something in the clip stays on it when the clip is steadied.
        - The first look at a clip takes time: about as long as the clip lasts, longer with something painted out. After that it is quick.
        """;
}
