namespace ClickTrail.Export.Ai;

/// <summary>The page about pictures: text behind what stands in front in one, and letters filled with one.</summary>
public static partial class GuideTopics
{
    private static string Pictures() => """
        # Pictures: text behind what stands in front, letters filled with a picture

        ## A title behind the subject of a picture

        A picture has a background, and something that stands in front: a person, a mug, a machine. Point at it with "subject", a box round it:
        [x, y, width, height] in shares of the picture (0 to 1, from its upper left corner), with a little background on every side. ClickTrail cuts it
        out and puts the text between the two. It is worked out on this computer, once for each picture.

        ```json
        { "kind": "card", "layout": "behind", "title": "SUMMIT", "subtitle": "Four days, one mountain", "image": "climber.jpg",
          "subject": [0.3, 0.15, 0.4, 0.85], "narration": "Four days, and one mountain." }
        ```

        "layout": "behind" is a card for this: the picture fills the frame, and the title is as large as it can be. Its place is found so that a
        little of it is hidden and every word can still be read. One to three short words look best. The subtitle stays in front, at the bottom.

        ## Any text, in any picture

        On an image or step scene, "behind": "subject" puts an element behind the subject of the scene's picture. On any scene, the id of a picture
        element puts it behind the subject of that picture. Text there is white with a soft shadow; color, size and style are yours to change.

        ```json
        { "kind": "image", "image": "climber.jpg", "subject": { "box": [0.3, 0.15, 0.4, 0.85], "shadow": 0.6 }, "seconds": 5,
          "elements": [ { "type": "text", "text": "2,814 m", "x": 0.5, "y": 0.28, "size": 4, "behind": "subject", "enter": "rise" } ] }
        ```

        ```json
        { "kind": "card", "title": "One mug a day", "layout": "left", "narration": "One mug a day.",
          "elements": [ { "type": "image", "id": "photo", "image": "mug.jpg", "x": 0.7, "y": 0.5, "width": 0.4, "subject": [0.35, 0.3, 0.35, 0.5] },
                        { "type": "text", "text": "HOT", "x": 0.7, "y": 0.4, "size": 3, "behind": "photo" } ] }
        ```

        ## When the cut is not right

        subject { box, keep, drop, mask, soft, shadow }:

        - keep [[x, y]]: places that belong to it, when a part was left out. drop [[x, y]]: places of the background that were taken along.
        - soft: 0 is a clean edge; 0.3 to 1 for hair and fur. shadow: how dark a shadow it throws on the text, 0 to 1.
        - mask: "climber-mask.png" in place of a box: a picture that is white where the subject is and black (or clear) elsewhere. "subject":
          "climber-mask.png" is its short form.

        "video check" says when a cut is doubtful: the subject touches its box on every side, its colours are those of the background, or a slightly
        smaller box would give another shape. It also says when too much of a text is hidden. Look at a frame (video frames) before you render.

        ## Letters filled with a picture or a clip

        "titleFill" on a card shows a picture, or a clip that plays, through the letters of its title. "textFill" does the same for a text element.
        The name of a file is enough. canvas.titleFill gives it to every card title.

        ```json
        { "kind": "card", "layout": "centered", "title": "SEA", "titleFill": "waves.mp4", "narration": "A day by the sea." }
        ```

        ```json
        { "kind": "card", "title": "", "seconds": 5, "narration": "Evening.",
          "elements": [ { "type": "text", "text": "EVENING", "x": 0.5, "y": 0.5, "size": 5, "enter": { "kind": "pop", "by": "letter" },
                          "textFill": { "image": "sunset.jpg", "zoom": 1.5, "y": 0.3, "drift": 0.2 } } ] }
        ```

        One or two short words, large and heavy, show the most of the picture: on a "centered" or "left" card the title is made as large as its words
        allow. The picture runs over the whole text, not over each letter. Marked words (*like this*) keep the accent colour. In full:

        - image or clip: the file. play { from, to, speed, play }: which part of a clip, and how; it plays again and again, without its sound.
        - x, y (0 to 1): which part is seen where the picture is larger than the words, 0.5 its middle. zoom: 1 just covers the words, 2 is twice as
          large. drift: a still picture moves slowly behind the letters, 0.2 of their width to the right (below 0: to the left).
        - readable: where the picture is as dark or as light as what is behind the letters, it is made lighter or darker, just enough to be read.
          false shows it as it is; "video check" says when words are lost. On a busy picture, give the text "style": "outline".
        - fix: as for pictures. Not together with titleColors or color2, and not on a "split" card.
        """;
}
