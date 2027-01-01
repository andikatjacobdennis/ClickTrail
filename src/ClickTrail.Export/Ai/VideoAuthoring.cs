using System.Text;
using ClickTrail.Core.Video;

namespace ClickTrail.Export.Ai;

/// <summary>
/// The guide an AI assistant reads before it writes a video or a playlist for ClickTrail to render: the workflow, the
/// format, scene recipes, the persona's style and the quality bar, and a complete example.
/// </summary>
public static class VideoAuthoring
{
    public static string Guide(IEnumerable<Persona> personas, IReadOnlyList<string> voices, Persona? chosen = null,
        IEnumerable<VideoTemplate>? templates = null)
    {
        var sb = new StringBuilder();
        sb.Append("""
            # Writing videos for ClickTrail

            ClickTrail renders professional, narrated, animated tutorial videos from JSON you write. You plan and write;
            ClickTrail speaks the narration on this computer, animates every layer, and saves an MP4 with chapters,
            subtitles of the narration, a description with chapter times, and a thumbnail.

            ## Workflow

            1. Understand the topic, the audience and their level. Gather what a real expert would cover: the problem it
               solves, the core idea, a realistic example, variations, pitfalls and when not to use it. Ask the author
               when something essential is unknown rather than guessing.
            2. For a series, plan the playlist first: an ordered list of videos, each teaching one idea and building on
               the previous ones (for design patterns: an introduction, then one pattern per video, then a comparison).
               Aim for 3 to 5 minutes per video: one idea, taught through why it matters. Say each thing once, in the
               place it is needed; no lists of objectives, no repeated summaries.
            3. Write each video as a composition (schema clicktrail.video.v1) and a playlist around them
               (schema clicktrail.playlist.v1). Put shared settings in the playlist's "defaults".
            4. Write all narration in the chosen persona's voice (below). The narration is the script: every scene's
               "narration" is spoken over it, and the scene lasts until it has been said.
            5. Check it with check_video (problems, length, pace and plain language, without rendering) and act on what
               it says. From a written script, rough_cut makes a first composition to start from.
            6. Render with render_video or render_playlist. If ClickTrail reports problems, fix exactly those and render
               again.

            ## A shape that teaches why

            1. The pain: real code that hurts, and the change request that makes it hurt.
            2. Why it hurts: name the force (what varies, what is tied together), and show the ripple of one change.
            3. The idea: the one-sentence insight, with a picture made for this video (an SVG you draw is best).
            4. The refactor: the code after, typed in, with the lines that matter highlighted; the UML if it helps.
            5. What you gained: make the same change again; now it is one new class.
            6. The cost: when not to use it, and what it costs.
            7. One thing to remember, and a question to think about.

            ## Scene recipes

            - Hook: a card scene with the video's promise ("Stop writing the same class five times").
            - Problem: a code scene showing the naive version, with "highlightLines" on the painful lines.
            - Idea: a diagram scene: boxes appear one by one ("appear" seconds), then the arrows. Use kind "interface",
              "abstract", "class", "object" or "note", and arrow styles "inherits", "implements", "uses", "creates",
              "contains", "calls". Positions are shares of the frame: x and y from 0 to 1 (0.5, 0.5 is the middle).
            - Build-up: code scenes with "reveal": true type the code in, with key sounds; split a long example into
              several scenes that each add a little. To move the viewer's eye while you explain, give a code scene
              "focus": the camera moves in on each part in turn.
            - Demo: step scenes show screenshots of a ClickTrail recording ("recording": the .ctrail path, "step":
              its number) with a zoom to the click, the pointer gliding to it and clicking, boxes, arrows, call-outs,
              spotlights and blur for anything private.
            - A human teacher's hand: the pointer stays on the screen and carries on from where the last scene left
              it, moves on gentle curves at a person's pace, settles, then clicks ("click": "left", "double" or
              "right" on a "pointer" overlay gives the press, the ripple and the click sound). Give the click's
              result as "step" (usually the next step) or "image" and the screen changes as the button comes up, as
              the program would: a menu opens, a tool is picked. Point at things while you talk about them (a pointer
              overlay without a click), rather than jumping from click to click.
            - Drawing (painting programs, signatures, diagrams by hand): a "draw" overlay moves the hand along
              "points" with the button held, and the drawing appears under the pen: with "step" (the screenshot that
              shows the finished drawing, usually the next step) and "reveal": "stroke" for a brush or pencil,
              "stretch" for a line, shape or selection dragged out, "none" for dragging something; without a picture
              the hand draws "ink" in "color" and "size", like a teacher marking the screen (circle a button, underline
              a word). Recorded drags already carry their points with times, so they keep the rhythm they were drawn
              with; for your own shapes give a few points and "smooth": true. "cursor": "pen" or "cross" suits drawing.
            - Recap: a card or text overlays with the three key points, then a closing card with a small practice task.
            - Output: a terminal scene (below) types each command and prints what it printed, in time with the words.
            - Chapters: give the first scene of each part a "chapter" name ("Step 2: The concrete products"); the video's
              chapters and description times then follow those names.
            - Cards can carry timed "text" overlays with "place": "bottom" that underline each point as the voice makes it.

            ## Recording a demo yourself

            When the user started ClickTrail's server with --allow-ui-control, you can capture real demos: open the
            program (ui_launch), call start_recording, then operate it with ui_find (to locate elements by name), ui_click,
            ui_type, ui_keys and ui_scroll, checking with ui_screenshot; call stop_recording with a .ctrail path and pass
            that recording to draft_video. The pointer moves like a person's hand. To draw (a painting program's canvas,
            say), pick the tool with ui_click, then ui_drag with the shape's points (a circle: about 24 points around it
            with "smooth": true; a house: its corners in order); each ui_drag is one stroke and becomes one drawing step
            in the video. Use ui_move to point at something you are about to explain.
            Work slowly and deliberately, one action at a time, wait for windows to open
            (ui_wait), never type passwords or personal data (ask the user to do that), and stop at once if a tool says
            the user took control back. Without that permission, ask the user to record the steps in ClickTrail.

            ## Timing

            Times are seconds from the start of the scene. A scene lasts at least "seconds" and grows to fit its
            narration (starting at "narrationStart", 0.35 by default), its overlays, zooms and diagram animations. Let
            visuals change at least every 6 to 10 seconds: split long explanations into several scenes.

            ## Format (clicktrail.video.v1)

            - title, description, tags: for the video site.
            - recording: a .ctrail project, needed only for step scenes.
            - canvas: resolution ("HD", "Full HD", "QHD", "4K UHD", …) or width/height (1080 × 1920 for vertical
              shorts), fps (15, 24, 30, 60), background and background2 (gradient colours), padding (0 to 0.3),
              cornerRadius, shadow, progressBar, hand (true by default: the pointer as a person's hand moves it;
              false: each pointer overlay appears, slides straight to its target and disappears at its "end"),
              motionBlur (true by default: a soft blur behind the pointer while it moves fast), backdrop
              ("gradient", "mesh": soft glows of the accent colour, "dots": a faint grid of dots, "stage": a faint grid of
              lines under a soft pool of light), drift (the dots or grid move slowly; off by default, as renders take longer),
              keyboard ("pc", the usual, or "command": how shortcuts are named, Ctrl or ⌘).
            - voice: name (from list_voices, "Heart" is enough for "Heart (natural, American, female)"; omit for the persona's voice), persona, pause, clickSounds, clickVolume (0 to 1), effects
              (quiet whooshes with slide, zoom and wipe transitions and pops as call-outs appear; off by default),
              panEffects (effects heard from where they happen, left or right; stereo), stems (voice, music and effects
              also saved as WAV files). Voice finishing, each off unless the user asks for it: eq, compressor (with a
              true-peak limiter), deEsser, and for the user's own recordings quietBreaths, gate, denoise (0 to 1: a steady
              noise taken from under the voice; 0.6 is a good start) and longestPause (seconds: longer pauses are shortened to it).
            - brand: accent colour, logo (PNG path), logoCorner, watermark text, watermarkCorner.
            - music: file (16-bit WAV) or style ("calm", "bright", "upbeat", "focused"), volume (0 to 1), duck (lower it
              under the voice), endOnTime (true by default: the music ends with the video), crossfade (seconds).
            - scenes: kind "card" | "code" | "diagram" | "terminal" | "memory" | "math" | "chart" | "structure" | "plot" | "game" | "step" | "image", or one of the kinds under "More pages" below, with title, subtitle, narration,
              narrationStart, seconds, caption (a caption bar along the bottom), transition ("fade", "cut", "slide",
              "zoom", "wipe", "focus": the old scene goes soft and the new one comes into focus, "duster": a duster
              wipes the old board away to show the new scene), and per kind:
              In a card's title (or the video's title, shown on the opening card), *word* is the accent: a slanted
              serif in the accent colour (Click*Trail* marks part of a word). ==words== get a highlighter stroke behind
              them. Use one or two marks in a title, no more. Chapters, captions and files get the title without the
              marks. \* is a plain star.
              - code: code, language, highlightLines (1 = first line), reveal, typingSeconds, typingSound, and focus
                [{ lines ("4-6"), at, end, zoom (true) }]: the lines are marked and the camera moves in until they fill
                about half the frame, then straight on to the next; focus N comes with sentence N + 1 (the first
                sentence shows the whole code) unless "at" says when.
              - diagram: nodes [{ id, title, kind, lines, x, y, appear, at, color }], edges [{ from, to, style, label, appear, at }],
                or simply diagram { text: ["Customer -> Order: places", "Order -> Payment: pays", "Dog --|> Animal",
                "Order: + total: decimal", "interface Pet"] }. Boxes with no x and y are laid out for you in layers
                (direction "down", or "right" for a pipeline) with the arrows routed round the boxes, and the pen draws
                them as a tutor would: each box when its title is said, each arrow once both its boxes are there. Say
                the boxes' names in the narration in the order to draw them. Kind "box" is a plain box; style "line"
                has no arrowhead. Keep a diagram to about 8 boxes; at most 30.
                A sequence diagram: diagram { type: "sequence", text: ["actor User", "User -> Shop: order(items)",
                "Shop -> Bank: charge(total)", "alt paid", "Bank --> Shop: approved", "else declined", "Bank --> Shop:
                declined", "end", "Shop --> User: receipt"] }: -> a call, --> a reply, ->> sent without waiting; note
                over A, B: text; loop / alt / else / opt / par … end. Write one sentence of narration per message after
                a first sentence that names the participants: each message is drawn with its sentence.
                Also type "state" (["[*] -> Idle", "Idle -> Playing: play", "Playing -> [*]", "Idle: entry / beep"];
                saying a state again lights it as the current one), "flow" (["lane Customer", "start -> Place order",
                "lane Shop", "Place order -> In stock?", "In stock? -> Pack: yes", "In stock? -> Say sorry: no",
                "Pack -> end"]: a name ending in ? is a decision; fork F and join J are bars) and "useCase"
                (["system Shop", "actor Customer", "Customer -- Place order", "Pay ..> Check card: include"]) and "er"
                (["Customer: id int PK", "Order: customer_id int FK", "Customer ||--o{ Order: places"]: crow's feet
                || one, |o none or one, o{ none or many, |{ one or many). Pictures for architecture: "database Db",
                "server Web", "queue Jobs", "browser", "user", "phone", "service", "function", "cache", "storage",
                "cloud", "balancer", "gateway". diagram { moves: ["Browser -> Api: GET /orders", "Api -> Browser:
                200 OK"] } runs a dot along each arrow in turn once the diagram is drawn. Zones round boxes:
                "zone Cloud: Web, Api", "zone Private in Cloud: Db" (nested), "package Billing: Invoice, Payment" (a
                folder); their boxes stay together. Components: "component Orders", "Orders provides IOrders" (a
                ball), "Billing requires IOrders" (a socket round it). A diagram scene can follow on from the
                diagram scene before it: diagram { inside: "Api" } zooms into its box Api and draws this diagram as
                its insides; { outOf: "Api" } zooms back out to this diagram; { changes: true } is a new version,
                its boxes gliding to their new places.
              - step: step; image: image (PNG/JPEG path). footage: a stretch of a recorded screen's video in their place (see the page "footage").
              - zooms [{ start, end, target: "click" | "region", x, y, width, height, scale, ease }].
              - music: this scene's music instead of the video's ("calm", "bright", "upbeat", "focused" or "none").
              - sounds [{ effect | file, at, volume (0 to 2), pan (-1 left to 1 right) }]: effects placed by hand;
                effect is "click", "pop", "whoosh", "swish", "riser" (builds 1.5 s to its peak), "hit", "ding",
                "chime", "tick" or "tock".
              - overlays [{ type, start, at, end, x, y, width, height, toX, toY, text, place, color }] with type "box",
                "highlight", "arrow", "spotlight", "blur", "text", "callout", "ripple", "pointer", "draw" or "keys".
                "pointer": from "start" it glides to toX, toY (x, y: where it starts; leave them out to carry on from
                where it is), arriving at "end" or in a person's time; "click": "left" | "double" | "right";
                step or image (the screen after the click); "cursor": "arrow" | "cross" | "pen" | "beam". "draw": points [[x, y] or [x, y, seconds], …],
                smooth, step or image (the finished drawing), reveal ("stroke", "stretch", "ink", "none"), size (the
                brush's width in pixels), color, cursor; "start" is when the pen goes down (the hand gets there first),
                "end" when it lifts.
                Positions are screenshot pixels and follow the camera. "text": x, y is its middle (in a scene without a
                screenshot, shares of the frame: 0.5, 0.5 is the middle); with no x, y it sits at "place"
                ("top", "center", "bottom"); "at" (seconds or { word }) starts any overlay on a word of the narration.
                "keys" shows a shortcut as key caps, each going down in turn with a key sound: text "Ctrl+Shift+P", a
                sequence "Ctrl+K, Ctrl+C", "Mod+S" for Ctrl or ⌘ by canvas.keyboard; command (its name under the keys,
                "Comment selection"), or program ("browser", "code-editor", "ide", "files", "terminal", "writing",
                "tables", "slides", "any") for the known name of the shortcut there,
                place ("top-right", "bottom-right", "bottom", "center", "pointer": beside it),
                theme ("light", "dark"), size (0.5 to 2). It stays 2.5 s after its keys come up unless it has an end;
                up to 3 stack up in one place; leave about a second between shortcuts. "image" places a
                picture (PNG, JPEG or SVG; x, y its centre and width its width as shares of the frame) that pops in.
              - narrationFile: your own recording for the scene; showPresenter: true or false for this scene.
              - pauseAfter: the silence after the words. Give a full beat (1 s or more) when viewers must spot,
                compare or absorb something; keep it short when the next scene goes on with the same thought.
              - countdown: thinking time in seconds after a question card's words: a ring ticks down with a soft
                tick each second and a chime, then the next scene gives the answer. Good for interview practice.
                countdownLabel: the ring's own words ("Say it out loud") instead of ready, think, answer next.
              - Let viewers take part: a card with choices ["double", "decimal"] and answer (1 = the first) asks a
                question; the right choice is marked after the thinking time (countdown, or 4 s), answerNote adds
                a few words under it. A code scene's gap { line, text } hides that text in a box until the answer
                types in. bug: true on a code scene with before shows the code before as a bug to spot, then fixes it.
                wrong: "the code done the wrong way" on a code scene shows it marked ✗ beside its code marked ✓; with
                rule: "A class has one job", that design rule is the heading over both. codeGlow: true (on the scene, or
                on the canvas for every code scene; on with style "lively") puts a soft light around the marked lines.
                try: true on a card holds a task (its title) with hints (points) for its seconds, a bar showing the
                time left. asked: "Priya" (or "") on a card shows its title as a viewer's question in a bubble.
              - code scenes: image (with imageAt) shows a picture beside the code, such as the screen it produces.
              - diagrams: scale draws few boxes larger; a node's highlights [{ start, end, text }] glow the box or
                mark the members containing text, timed to the words ("look at the return types").
            - canvas also: codeWindow ("dark" or "plain"), codeMenus, captions (narration burned in), captionWords
              (with captions: a few words at a time, the word being said lit up, timed to the voice itself), signpost
              (the chapter's name at the top), readableFont.
            - Captions: canvas.captionLook { preset: "box" (the usual dark box), "outline", "shadow", "highlight" (each
              line on a band of colour) or "bold" (large outlined capitals); color, highlight, background, capitals,
              size 0.7 to 1.6 }. canvas.captionPlace (or a scene's own captionPlace): "bottom", "top", or "auto" (the
              screen fills the room and each scene's captions sit at the bottom or top, whichever covers less of what
              it points at). Emoji in the narration show in colour in the captions and are never said aloud.
              canvas.soundCues: true captions the sounds that matter ([calm music], [click], [typing], [whoosh]) for
              viewers who cannot hear. Every .mp4 also gets name.srt, a styled name.vtt, name.ttml and
              name.transcript.txt; captions faster than 17 characters a second are flagged in the notes and publish.txt.
            - Two voices: speakers [{ name, voice, pace, color }] and each scene's speaker. Captions name who speaks.
            - Other languages: language (the narration's, default "en"), languages [{ code, name, voice, pace }] and each
              scene's translations { "fr": "…" } (write the translation yourself). Each language becomes a sound track
              inside the .mp4 with its own captions, plus name.fr.m4a, .srt and .vtt; scenes wait for the longest.
              Natural voices speak Spanish, French, Italian, Brazilian Portuguese and Hindi; list_voices shows them.
            - Audio description: a scene's description ("A dialog box opens with a green Save button.") is said after
              its narration on a separate sound track (voice.describer picks the voice); the scene waits for it.
            - "layout": "behind" puts a card's title behind the person or thing in its picture; "titleFill": "sea.mp4" shows a
              picture or a clip through its letters (page "pictures").
            - A shaky, grainy or flickering clip is put right with "repair": "steady clean even" on its element; repair also
              paints things out of it and gives it another sky (page "filmed"). Text, pictures and shapes can lie on a wall, a sign or
              a screen in a clip and stay on it as the camera moves: "track" with "corners" (the same page). A film of your face
              can move a stage's character or the presenter: "face": "me.mp4" (the same page).
            - A closing card with "layout": "end-screen" leaves room for the video site's end-screen links (two
              videos and a subscribe button, labelled by the card's first three points) and lasts at least 8 seconds.
            - presenter: { "style": "mascot" } (the built-in 3D pen) or an image; label (a word on the pen), corner (without one,
              the pen stands at the bottom left; at the right it points to the left), size, onCards, and
              "appears": "key-moments" to bring it in only for the welcome, the problem, reviews, a quiz and the
              goodbye. Use it sparingly: the content is the star. fix (below) on the presenter: { "key": "green" } makes
              the green screen behind a person see-through.
            - secrets, on the video or on one scene: ["DB_PASSWORD"] (what stands after that name) or { "DB_PASSWORD": "its value" }
              (the value wherever it stands, too). Code, consoles, tables and settings then show the name with dots, and nothing
              made from the video holds the value. The video's own file does when you write it there: names alone are often
              enough. Use it for every password, key and token, and write invented values, never real ones.
            - Teaching code:
              - A countdown on any scene: an overlay { "type": "countdown", "seconds": 3 to 6, "text": its words,
                "place": "top-right" | "bottom-right" | "center", "start" } keeps the code or picture on the screen
                while viewers think. Without a start it begins after the words, and the scene waits for it. Quiet ticks;
                the last three seconds turn amber with a thicker ring, so the change is seen without colour too.
              - terminal scenes: title, prompt ("> " by default), theme ("dark" or "light") and steps [{ command,
                output: [lines] or outputFile (a saved run; colour codes are taken out), at }]. Each command types with
                key sounds, then its output prints a few lines at a time and scrolls like a real console. Step N comes
                with sentence N of the narration unless "at" gives seconds or { "word": "run", "occurrence": 1 }.
                A long output: keep ["7", "12-14", "-1" or words of a line] on its step leaves the lines that matter once it is
                printed, with "… 40 lines" for the others. A log: a step { filter: "error" } types it into a bar, and only the
                lines with these words stay, counted and marked, until the next command or { filter: "" }.
                focus [{ step, lines ("2" or "1-3"; 0 is the command), at, end, zoom (true) }] marks output lines with a
                tint, an outline and a bar, and brings them closer; it ends at the next focus or the next command, and
                scrolls back to lines that have gone up out of the window.
              - memory scenes: code and language beside a diagram, and steps [{ codeLine, stack: [{ name, variables:
                [{ name, type, value | ref }] }], heap: [{ id, type, value, fields: [{ name, type, value | ref }] }],
                note, at, statics: [{ name, type, value | ref }] }]. A ref names a heap object's id (an arrow is drawn
                to it) or "null" (a crossed box). Static fields go in a box of their own above the stack: they outlive
                every frame and keep what they point at alive. A step that leaves out stack, heap or statics keeps the
                last one. Step N comes with sentence N; what changed flashes
                with an outline, new objects pop in, objects let go fade out. With fadeUnused: true on the scene you
                need not let them go yourself: an object that nothing points to any more is worked out, marked
                "unused" and fades. Show a value type copied by giving the
                copy its own value; show boxing as a new heap object.
              - math scenes: math [{ tex, at, note, say }], formulae in the usual backslash notation ("x = \frac{-b \pm
                \sqrt{b^2-4ac}}{2a}"), one line under another with the equals signs lined up; line N comes with
                sentence N. A line that keeps most of the one before is a step of working and what changed is lit.
                Name a part with \class{name}{…}: it keeps its colour and underline on every line and moves to its
                place on the next. parts [{ name, show, mark, markEnd, circle }] show it, light it or circle it at
                its words. numbered: true numbers the lines as a proof, each note its reason. write: "type" (symbol
                by symbol, with key sounds), "pen", "chalk", "brush" or "crayon" (written by hand, the tool shown);
                board: "chalkboard" or "whiteboard" behind it. wipes [{ at, lines }]: a duster wipes those lines,
                or all the working so far, and later lines start at the top again. In JSON write each backslash twice.
                sameBoard: true leaves the working of the maths scene before on the board and goes on under it, until a
                wipe clears it. Title, notes and numbers are in the same handwriting (handwriting: false prints them).
                A formula can also stand in other words, "so $x^2$ grows": in titles, captions, labels, comments of
                code. The voice says it in plain words; say on a line, \say{…} in the formula or voice.pronounce
                ("\hbar": "h bar") changes them. write and board also draw these scenes by hand: diagram, automaton, geometry, logic.
                write on an arrow, box, highlight, text, callout or draw overlay draws that one by hand.
              - chart scenes: chart { type ("column", "bar", "line", "area", "pie", "donut", "scatter", "histogram"),
                labels, series [{ name, values, color }] or table ("figures.csv": the first row names the series, the
                first column holds the labels), stacked, depth (true: columns as boxes on a floor, a tilted pie with
                thickness, a scatter in a box; the camera moves slowly round it unless turn: false), prefix ("₹"),
                suffix ("%"), decimals, xTitle, yTitle, zTitle, min, max, bins, trend (a dashed line of best fit),
                values (every value written), callouts [{ label | point, series, at, text }], style ("sketch": drawn by
                hand, pencil strokes and wobbly lines) }. Give a chart a scene "source" naming where its figures come
                from. The parts build in one
                after another, then callout N comes with sentence N + 1: the rest step back and the value shows beside
                it. Pick the type by the job: change over time a line; comparing a few amounts columns, or bars when
                the labels are long; shares of a whole a pie or donut (at most 6 slices); two measures of each thing a
                scatter (points [[x, y]], or [[x, y, z]] in depth); how values spread a histogram (series values are
                the raw figures). Up to 8 series; the colours are told apart with colour blindness too.
              - plot scenes: plot { type ("axes", or "line" for a number line), x [from, to], y, xStep, yStep, xTitle,
                yTitle, steps [...] }: step N comes with sentence N + 1 (or at "at"), one thing a step: curve
                ("x^2 - 3x + 2", "sin(x)", "n log2(n)"; label), point ([x, y], or [x] on the curve; guides: true for
                dashed lines to the axes), tangent (an x on the curve: its slope is written), area ([a, b] under the
                curve: its size is written), segment ([[x1, y1], [x2, y2]], arrow: true for a vector); on a number line
                point ([x]), jump ([from, to], an arc with +5 above it) and interval ([from, to], null for no end;
                open [false, true]). of: 2 picks the second curve. Compare growth on x [1, 20], y [0, 100]: curves "n",
                "n log2(n)", "n^2", each with its label.
              - game scenes: game { map (rows of letters: "#" ground, "1" to "9" tiles, a space nothing), key
                ({ "o": "gem", "B": 4 }: a letter is a tile number or a sprite placed there), sprites { name: { sheet
                ("sample:runner", "sample:blob", "sample:gem", or the author's own sheet with frame [16, 16] and moves
                { walk: { row, count, fps, loop } }), at [column, row] } }, steps [{ at, sprite, do: "walk" | "run" |
                "jump" | "wait" | "turn" | "play" | "hit", to (a column), move, seconds, points }], score: true,
                health: 3 }. The level scrolls with the sprite; a jump to a column lands on what is there. view:
                "above" shows a map from above at an angle: "#" grass, sample tiles 2 path, 3 water, 4 sand, 5 field,
                6 tree, 7 rock, 8 flowers; sprites "sample:walker" (eight directions) and "sample:house"; steps walk
                to a "cell": [column, row] the shortest way round water, trees and rocks; do: "build" makes a
                building rise; together: true starts a step with the one before. Never copy a game's characters,
                levels or music: use the samples or the author's own art.
              - stage scenes: stage { backdrop ("sample:room", "sample:park", "sample:plain" or a picture),
                characters { name: { rig ("sample:kid", "sample:grown", or the caricatures "sample:pal" and "sample:boss"), x (0 to 1), size, view ("front",
                "three-quarter", "side", "back"), colours { shirt: "#3E6FB0" }, holding } }, props { name: { sample
                ("book", "cup", "ball", "letter", "key", "apple"), at [x, y] } }, steps [{ at, together, who, do }] }.
                do: "walk" (x), "run", "turn" (view, facing), "jump", "look" (target or point), "feel" (feel or mix),
                "say" (target: the one spoken to; until: the word the line ends on), "wave", "point", "reach",
                "hold" (prop: picks it up, bending for one on the floor), "give" (prop, target), "shake" (target:
                hands), "clap", "think", "thumbs", "shrug", "nod", "pose", "colours", "wait". The first character
                says the narration when no step says. Mouths take the shape of each sound, listeners look at the
                speaker and react to "!" and "?", and small hand moves land on stressed words. A step waits until
                the same character's legs, arms, head or face are free. Walk next to someone before give or shake.
              - flow scenes: flow { stations [{ name, every (the first: seconds between new items) or seconds
                (each step: how long an item takes), workers (at once, 1 to 6) }], items, clock ("second",
                "minute", "hour": what a second of video stands for), unit ("orders"), changes [{ at, station,
                workers, seconds, every }] }. A small factory: items ride belts, queue in front of the slowest step
                (marked as the bottleneck once 3 wait) and stack at the end; a card counts them and the rate. Make
                one step slower than items come in to show a bottleneck, then a change to show it fixed.
              - layers scenes: layers { items [{ name, note, colour, look ("plain", "glass", "screen", "board"),
                thickness (0.01 to 0.3), at, blocks [[x, y, width, depth, height]] }], the top layer first; shape
                ([1, 2] a phone, [2, 1.3] a layer of a program), apart, together, side ("right" or "left") }. It
                starts together in the middle, lifts apart while it glides aside, and points out each layer with a
                numbered mark and a line to its name. Give each layer an "at" word to point it out as it is said.
                9 layers at most. For the layers of a program, request { text: "Show my orders", answer: "3 orders",
                to ("Cache": the layer that answers; the lowest when left out), at, back }: once the layers have been
                named, a small sign goes down beside them, each layer lit as it stops there, and the answer comes back up.
              - structure scenes: structure { type ("array", "stack", "queue", "list"), items ([5, 2, 9]), name,
                bars (values drawn as bars too), steps [{ at, compare [i, j] (or [i] against the value looked for),
                swap [i, j], pointers { "low": 0, "high": 9, "mid": null }, done [i], mark [i], set { index, value },
                push, pop: true, enqueue, dequeue: true, insert { index, value }, delete, reverse: true, note }] }.
                Step N comes with sentence N + 1; one change a step. Or sort: "bubble" | "selection" | "insertion" |
                "quick" (speed: seconds a comparison) to show every comparison and swap with their counts; 6 to 8
                items keep it short. A list changes one arrow at a time; a call stack is a stack of "f(3)" items.
                type "hash" (buckets: 7, probe: "chain" | "linear"), "heap" (order: "min" | "max"; steps push, pop: true,
                build: true) and "tree" (a binary search tree; balance: true keeps it an AVL tree; steps rotateLeft,
                rotateRight) take steps add, find and remove: each hash, comparison and swap is shown with its working.
                type "table" (rows, columns, cells; steps fill { row, column, value, from [[r, c]] }), "calls" (steps
                call "f(2)" and return 1), "sets" (sets [{ name, items }]; steps light "A & B", with | & - ^) and "map"
                (pairs [{ key, value }]; steps put, get, remove). A table or call tree can solve by itself: solve "lcs" or
                "edit" with texts ["ABCB", "BDCA"], or "fibonacci" or "factorial" with n (a call tree: memo: true).
                type "graph": items are the nodes (short names), edges ["A-B 4", "B-C 2"] (directed: true for one way;
                positions { "A": [0, 0.5] } to place them, else laid out for you). It can solve by itself: solve "bfs",
                "dfs", "dijkstra" or "prim", with from (and to, for bfs and dijkstra); or take steps visit "B", look "A-B",
                take "A-B", labels { "B": 4 }, path ["A", "B", "C"], with push/pop or enqueue/dequeue for the list beside it.
              - Smoke on any scene: an overlay { "type": "smoke", "start", "size": 0 to 1, and x, y, width, height to
                keep it to a part of the frame, toX, toY for the way it drifts }; it rises by default.
              - A change to code: a code scene's before (the old code) and code (the new). The lines taken out turn
                orange, are struck through and marked ✗, then close up; the new lines open and type in, blue with a ✓.
                It happens at changeAt (seconds or { "word": … }), else with the second sentence.
              - terms [{ term, meaning (3 to 8 words), say }]: the first time a term is said ("say" if it is spoken
                differently, like "list of T" for List<T>), a small label shows it and its meaning at the top left long
                enough to read: 2.5 s for a few words, up to 5 s for a long meaning. Beside the .mp4 comes name.glossary.txt, the terms in the order they are said.
              - Highlight overlays have a darker edge as well as their tint.
            - Cutting and pacing:
              - voiceEarly (a J-cut: the scene's voice starts this many seconds, up to 5, over the end of the scene
                before) and voiceCarry (an L-cut: the voice carries on over the next scene's picture). Captions follow
                the voice.
              - freezes [{ at, seconds, text, x, y }]: the picture stops with a call-out pointing at x, y while the words
                explain, then plays on. speedUps [{ start, end, rate (4), ramp (1 s of easing), badge }]: dull stretches
                (typing, waiting, a long drag) played faster, easing in and out, with a small "4×" badge. Times of
                overlays, zooms and the hand stay times of the action: a freeze moves everything after it later.
              - punchIn { scale (1.15), at, x, y }: a jump closer on a cut, to hide a jump within the same shot.
              - canvas.cutsOnBeat: every cut on a beat of the music (a style's beat, or your own music's, found by
                listening; scenes grow by less than a beat).
              - coldOpen { scene, from, seconds (5), narration, label }: that moment first, as a hook ("Coming up"), then
                the intro. level ("Beginner") and needs (what to know first) show on the opening card with the
                video's length. goals { items, title, end, say }: a card after the intro with what the viewer will be
                able to do (the chapter names when no items), ticked off one by one before the closing card.
                cheatSheet: true and practice: true also write a cheat sheet (PDF) and practice files (a start and a
                solution for each gap, bug and task) beside the video.
                recap { title, say, pointSeconds }: a card before the closing card listing the chapter names;
                with chapters: true, also a card at the end of each chapter with the key terms it said (chapterTitle).
                render_video's teaser (seconds of each chapter) makes a short teaser from the chapters instead.
              - voice.wordsPerMinute: the pace to aim for (150 is calm teaching); check_video says which scenes are far
                from it and the "pace" that would fix them. It also flags pictures still for over 12 s, an intro over
                20 s, silences of over 3 s with nothing new on the screen, stretches of 40 s with nothing new (add a
                zoom, a picture or a new view), sentences over 22 words, words with a plainer form, and idioms.
              - Narrating it yourself: record a sentence at a time (scene-02-1.wav, scene-02-2.wav), with retakes
                (scene-02-1-take2.wav); the clearest take of each is kept, or the one named -best.
            - look (colour and finish), each off unless the user asks for it: preset ("clean", "warm", "cool",
              "cinematic"), exposure (-2 to 2 stops), contrast, saturation and temperature (-1 to 1), cube (a .cube look
              file) with cubeStrength (0 to 1), and for a film feel grain, vignette and lightLeaks (0 to 1; keep them
              low, 0.1 to 0.3). On the video, or on a scene for that scene alone. The dark or bright parts alone, curves, one
              colour changed, black and white and two pictures matched are in the page "colour".
            - fix (for screenshots and pictures, worked out once as they load), each off unless the user asks for it:
              sharpen and denoise (0 to 1), key ("green", "blue", a colour like "#00B140", or "dark" or "bright"), auto (true: automatic
              exposure and white balance for a webcam or phone picture). On the video, a scene or the presenter.
            - canvas.safeAreas: true for a check render only. It draws the safe areas over the video and saves a list of
              any text that crosses them beside it; turn it off for the finished video.
            - Shapes: a square (1080 × 1080), portrait (1080 × 1350) or vertical (1080 × 1920) canvas gets larger text
              and captions; on a vertical one, text, captions and the presenter stay clear of the bands and buttons
              video sites put over it. canvas.reframe (on for every shape but wide): screens are cut to the frame
              around the click, a zoom or what is pointed at, so they fill it; when a scene's clicks are too far apart
              for one cut, the camera moves across to each in time. render_video's preset ("long", "short",
              "square", "portrait", "master", "email") or shape makes the same video for another place; chapter, first_scene
              and last_scene, or from and to (seconds), cut a vertical short from part of it with word-by-word
              captions and a closing card pointing to the full lesson.
            - encoding: codec ("h264", plays everywhere; "hevc", a smaller file for the same picture), quality (1 to
              100, 90 unless set: calm scenes take little room and still frames stay still), encoder ("auto": the
              graphics card's where there is one; "software": the system's own, only when a video shows faults) and
              megabytes (the most the file may take, such as 25 to send it: when it would be larger, the picture is
              coded once more, each part as well as fits, and the result says what it came to). render_video takes
              megabytes too, and its preset "email" makes a small copy for a mail.
            - For the video site: links [{ text, url }] and credits (lines) for the description; credit on the music,
              a scene's picture, an image overlay, a sound or the presenter's picture names who made it; cards
              [{ scene, at, text, link }] say when to show the site's cards (their times are written out to copy);
              thumbnails (up to three to compare) [{ text (a few big words), subtitle, scene (whose screen is shown,
              cropped round its click) or image, crop { x, y, width, height }, color, outline, side ("left" or
              "right": where the words go) }]. Beside the .mp4 come the thumbnails, a sheet showing them at list
              sizes, the description to paste and a publishing sheet with checks (title length, key words in the
              first lines, chapters, hashtags), the card and end-screen times and the credits; the title,
              description, key words, chapters and cover picture are also written inside the .mp4.
            - Pictures: draw your own SVG for each video (simple shapes, the brand colours, one idea per picture)
              rather than generic icons; a picture should show this video's example, not decorate it.

            ## More pages

            Each has a page of its own: ask get_video_guide with "topic" (or "ClickTrail video guide --topic elements"). The first
            are for any scene; the others are kinds of scene, each { "kind": "bits", "bits": { … } }.

            """);
        sb.Append('\n').Append(GuideTopics.List()).Append('\n');
        sb.Append("""
            ## Playlist (clicktrail.playlist.v1)

            { "schema": "clicktrail.playlist.v1", "title": …, "description": …, "tags": […],
              "defaults": { "canvas": {…}, "voice": {…}, "brand": {…}, "music": {…}, "encoding": {…} },
              "videos": [ composition, composition, … ] }

            ## Compilation (clicktrail.compile.v1)

            One long video from parts of others: a whole course, or every lesson's recap. compile_video (or
            "ClickTrail video compile list.json --out all.mp4") takes
            { "schema": "clicktrail.compile.v1", "title": …, "titleCards": true,
              "sources": [ { "video": "lesson-01/video.json", "chapters": ["Recap"] | "scenes": "3-7" (or none: all),
                             "id": "START-010", "title": … }, … ] }.
            Paths are found next to the compilation; pictures next to each video. Each part gets a title card (its
            title, with its id under it) and its chapters are named "<id> <chapter>". A chapter runs to the next one
            but not into a video's closing card. Spoken narration is reused from the cache; the look, voice and music
            are the first video's.

            ## Writing narration

            Write for the ear: short sentences, contractions, one idea at a time. Spell out what a voice would stumble
            on: "C sharp", "angle brackets T", "dot", "equals". Never read code character by character; explain what
            it does and why. Refer to what is on screen ("this highlighted line", "the arrow from Client").

            """);
        sb.Append("\n").Append(Personas.QualityBar).Append("\n\n## Personas\n\n");
        foreach (var p in personas)
        {
            sb.Append("### ").Append(p.Name).Append(" (\"").Append(p.Id).Append("\")").Append(p == chosen ? " — chosen" : "").Append("\n\n")
              .Append(p.Summary).Append("\n\n")
              .Append("Style: ").Append(p.StyleGuide).Append("\n\n");
            if (p.Sample.Length > 0) sb.Append("Sounds like: \"").Append(p.Sample).Append("\"\n\n");
            if (p.Voice is { } v) sb.Append("Voice: ").Append(v).Append(voices.Contains(v) ? "" : " (not installed here; another voice is used)").Append("\n\n");
        }
        sb.Append("""
            ## Templates (designs)

            A template is a reusable design: background, accent colour, card layout ("centered", "left", "split") and
            animation ("rise", "zoom", "wipe", "typewriter", "words": the title a word at a time), caption style ("bar", "pill", "minimal"), the transition
            between scenes ("fade", "cut", "slide", "zoom", "wipe", "focus") and its length, and opening, closing and section
            cards. Name one with "template": "id" in a composition or in a playlist's "defaults"; whatever the
            composition sets itself wins. The opening and closing cards are added (or, when the first or last scene has
            "role": "intro" / "outro", that scene is restyled and keeps its words). Mark chapter dividers with a card
            scene with "role": "section". Card text in templates may use {title}, {description}, {series}, {part},
            {next} and {channel}; a line whose value is unknown is left out. New templates can be saved with
            save_template (JSON with id, name, description, canvas, brand, intro, outro, section, transition).


            """);
        foreach (var t in templates ?? VideoTemplates.BuiltIn)
            sb.Append("- \"").Append(t.Id).Append("\": ").Append(t.Name).Append(" — ").Append(t.Description).Append('\n');
        sb.Append("\n## Voices on this computer\n\n");
        sb.Append(voices.Count == 0 ? "None: narration cannot be spoken until a voice is added (Settings > Video in ClickTrail).\n"
            : string.Join("\n", voices.Select(v => "- " + v)) + "\n");
        sb.Append("\n## Example\n\n```json\n").Append(Example().ToJson()).Append("\n```\n");
        return sb.ToString();
    }

    /// <summary>A short, complete composition showing every kind of scene except recorded steps.</summary>
    public static VideoComposition Example() => new()
    {
        Title = "Strategy pattern in C#",
        Description = "Swap an algorithm at run time without if-else chains.",
        Tags = new() { "designpatterns", "csharp" },
        Voice = new VoiceLayer { Persona = "friendly-teacher" },
        Brand = new BrandLayer { Watermark = "Design Patterns · Part 3" },
        Scenes =
        {
            new Scene { Kind = SceneKind.Card, Title = "Strategy pattern", Subtitle = "Design patterns in C sharp", Seconds = 3,
                        Narration = "Hello friends! Today we learn the strategy pattern. Very simple, and very powerful." },
            new Scene
            {
                Kind = SceneKind.Code, Title = "Checkout.cs", Language = "csharp", HighlightLines = new() { 3, 4, 5 },
                Code = "public decimal Total(Order order, string method)\n{\n    if (method == \"card\") return order.Amount * 1.02m;\n" +
                       "    if (method == \"wallet\") return order.Amount;\n    if (method == \"cod\") return order.Amount + 40;\n" +
                       "    throw new ArgumentException(method);\n}",
                Narration = "See this method. Every new payment type means one more if. It keeps growing, right?",
            },
            new Scene
            {
                Kind = SceneKind.Diagram, Title = "The idea", Transition = TransitionKind.Slide, Seconds = 5,
                Narration = "So we take each rule out into its own class. All of them follow one interface, and Checkout just uses it.",
                Nodes =
                {
                    new DiagramNode { Id = "checkout", Title = "Checkout", X = 0.2, Y = 0.5, Lines = { "- strategy: IPaymentFee" } },
                    new DiagramNode { Id = "fee", Title = "IPaymentFee", Kind = NodeKind.Interface, X = 0.6, Y = 0.25, Appear = 0.8, Lines = { "+ Apply(amount): decimal" } },
                    new DiagramNode { Id = "card", Title = "CardFee", X = 0.45, Y = 0.75, Appear = 1.6 },
                    new DiagramNode { Id = "cod", Title = "CashOnDeliveryFee", X = 0.8, Y = 0.75, Appear = 1.9 },
                },
                Edges =
                {
                    new DiagramEdge { From = "checkout", To = "fee", Style = EdgeStyle.Uses, Appear = 2.4 },
                    new DiagramEdge { From = "card", To = "fee", Style = EdgeStyle.Implements, Appear = 2.8 },
                    new DiagramEdge { From = "cod", To = "fee", Style = EdgeStyle.Implements, Appear = 3.0 },
                },
            },
            new Scene
            {
                Kind = SceneKind.Code, Title = "PaymentFees.cs", Language = "csharp", Reveal = true, TypingSeconds = 5,
                Code = "public interface IPaymentFee\n{\n    decimal Apply(decimal amount);\n}\n\n" +
                       "public sealed class CardFee : IPaymentFee\n{\n    public decimal Apply(decimal amount) => amount * 1.02m;\n}",
                Narration = "Now just observe. One interface, with one method. And each fee is a small class of its own.",
            },
            new Scene { Kind = SceneKind.Card, Title = "Try it yourself", Subtitle = "Add a WalletFee without touching Checkout",
                        Narration = "That's it, friends! Now you try. Add a wallet fee, without changing Checkout even once." },
        },
    };
}
