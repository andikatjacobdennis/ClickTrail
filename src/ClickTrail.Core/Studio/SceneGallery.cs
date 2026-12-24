using System.Text.Json.Nodes;
using ClickTrail.Core.Video;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Studio;

/// <summary>A scene to start from, put into a video with one click.</summary>
/// <param name="Json">The scene as it is written into the file.</param>
public sealed record GalleryScene(string Group, string Name, string About, string Json)
{
    public JsonObject Scene() => (JsonObject)JsonNode.Parse(Json)!;

    /// <summary>The same with its name in the language of the windows. What the scene itself says stays as it is.</summary>
    public GalleryScene InWords()
    {
        string about = T(About);
        return this with { Group = T(Group), Name = T(Name), About = char.ToUpper(about[0], System.Globalization.CultureInfo.CurrentCulture) + about[1..] };
    }
}

/// <summary>Ready-made scenes: the parts every lesson has, diagrams, structures, and one of each kind of scene.</summary>
public static class SceneGallery
{
    public static IReadOnlyList<GalleryScene> All { get; } = Written().Concat(Kinds()).ToList();

    private static IEnumerable<GalleryScene> Written()
    {
        yield return new(N("Start and end"), N("Opening"), N("The title, and one sentence that says what the video gives"), """
            { "kind": "card", "role": "intro", "title": "Read a file in *three lines*", "subtitle": "C# for beginners", "narration": "In the next five minutes you will read a file, safely, in three lines.", "seconds": 4 }
            """);
        yield return new(N("Start and end"), N("What you will learn"), N("Three points that come one by one"), """
            { "kind": "card", "title": "What you will learn", "points": [ { "text": "Open a file" }, { "text": "Read it line by line" }, { "text": "Close it, always" } ],
              "narration": "First you open a file. Then you read it line by line. And at the end you close it, always." }
            """);
        yield return new(N("Start and end"), N("Chapter"), N("A card that opens the next part"), """
            { "kind": "card", "role": "section", "chapter": "Reading line by line", "title": "Reading line by line", "layout": "chapter", "narration": "Now we read it, one line at a time.", "seconds": 3 }
            """);
        yield return new(N("Start and end"), N("Recap"), N("What was said, once more in short"), """
            { "kind": "card", "title": "Recap", "points": [ { "text": "using closes the file" }, { "text": "ReadLine gives one line" }, { "text": "null means the end" } ],
              "narration": "Let us look back. The word using closes the file for you. ReadLine gives you one line. And null means you are at the end." }
            """);
        yield return new(N("Start and end"), N("Closing"), N("An end screen, with room for links to other videos"), """
            { "kind": "card", "role": "outro", "layout": "end-screen", "title": "Thanks for watching", "points": [ { "text": "The next lesson" }, { "text": "The whole series" } ], "narration": "Try it on a file of your own. In the next lesson we write one.", "seconds": 10 }
            """);
        yield return new(N("Teach"), N("Code walk"), N("Code, with the lines that are talked about lit"), """
            { "kind": "code", "title": "Reading a file", "language": "csharp", "code": "using var file = File.OpenText(\"notes.txt\");\nstring? line;\nwhile ((line = file.ReadLine()) != null)\n{\n    Console.WriteLine(line);\n}",
              "focus": [ { "lines": "1", "at": { "word": "opens" } }, { "lines": "3", "at": { "word": "until" } }, { "lines": "5", "at": { "word": "print" } } ],
              "narration": "The first line opens the file. The loop reads one line after the other, until there are none left. And here we print each line." }
            """);
        yield return new(N("Teach"), N("Quiz"), N("A question, time to think, then the answer"), """
            { "kind": "card", "title": "What does ReadLine give at the end of the file?", "choices": [ "An empty text", "null", "An error" ], "answer": 2, "answerNote": "null: there is no line any more.", "countdown": 5,
              "narration": "A quick question. What does ReadLine give you at the end of the file?" }
            """);
        yield return new(N("Teach"), N("Pause and try"), N("A task with hints, and time to do it"), """
            { "kind": "card", "try": true, "title": "Your turn: count the lines of a file", "points": [ { "text": "Start at zero" }, { "text": "Add one for each line" } ], "seconds": 12,
              "narration": "Now you. Count the lines of a file. Pause the video, and try it." }
            """);
        yield return new(N("Teach"), N("Commands"), N("A terminal that types commands and prints what they say"), """
            { "kind": "terminal", "title": "Make and run it", "prompt": ">", "steps": [ { "command": "dotnet new console -o Notes", "output": [ "The template \"Console App\" was created successfully." ] }, { "command": "dotnet run --project Notes", "output": [ "Hello, World!" ] } ],
              "narration": "We make a new project. The first command writes the files. The second command builds and runs it." }
            """);
        yield return new(N("Teach"), N("Worked formula"), N("A calculation written line by line, each with its reason"), """
            { "kind": "math", "title": "Solve the equation", "write": "pen", "math": [ { "tex": "2x + 3 = 11" }, { "tex": "2x = 8", "note": "take 3 away on both sides" }, { "tex": "x = 4", "note": "halve both sides" } ],
              "narration": "We want x alone. First we take three away on both sides. Then we halve both sides, and x is four." }
            """);
        yield return new(N("Diagrams"), N("Class diagram"), N("Classes, what they hold and how they belong together"), """
            { "kind": "diagram", "title": "A shape and its kinds", "nodes": [ { "id": "shape", "kind": "abstract", "title": "Shape", "operations": [ "+ Area(): double {abstract}" ] }, { "id": "circle", "title": "Circle", "attributes": [ "- radius: double" ], "operations": [ "+ Area(): double" ] }, { "id": "square", "title": "Square", "attributes": [ "- side: double" ], "operations": [ "+ Area(): double" ] } ],
              "edges": [ { "from": "circle", "to": "shape", "style": "inherits" }, { "from": "square", "to": "shape", "style": "inherits" } ],
              "narration": "Every shape has an area. A circle works it out from its radius. A square works it out from its side." }
            """);
        yield return new(N("Diagrams"), N("Sequence"), N("Who calls whom, from the top down"), """
            { "kind": "diagram", "title": "An order is placed", "diagram": { "type": "sequence", "text": [ "actor User", "User -> Shop: order(items)", "Shop -> Stock: reserve(items)", "Stock --> Shop: reserved", "Shop --> User: order number" ] },
              "narration": "The user places an order. The shop asks the stock to keep the items. The stock says yes. And the user gets an order number." }
            """);
        yield return new(N("Diagrams"), N("Flow"), N("Boxes and arrows, drawn one after another"), """
            { "kind": "diagram", "title": "From idea to video", "nodes": [ { "id": "a", "kind": "box", "title": "Write" }, { "id": "b", "kind": "box", "title": "Check" }, { "id": "c", "kind": "box", "title": "Render" } ],
              "edges": [ { "from": "a", "to": "b", "style": "calls" }, { "from": "b", "to": "c", "style": "calls" } ], "narration": "You write it. You check it. And ClickTrail renders it." }
            """);
        yield return new(N("Structures"), N("Linked list: insert"), N("A value put between two others, link by link"), """
            { "kind": "structure", "title": "Insert into a list", "structure": { "type": "list", "name": "numbers", "items": [ 3, 5, 9 ], "steps": [ { "insert": { "at": 2, "value": 7 } } ] },
              "narration": "Three values, each knows the next. Seven goes between five and nine: only two links change." }
            """);
        yield return new(N("Structures"), N("Sort: step by step"), N("Every comparison and every swap of a sort"), """
            { "kind": "structure", "title": "Bubble sort", "structure": { "type": "array", "name": "numbers", "items": [ 5, 2, 8, 1 ], "bars": true, "sort": "bubble" },
              "narration": "Bubble sort looks at two neighbours at a time. When the left one is larger, they change places." }
            """);
        yield return new(N("Structures"), N("Search tree"), N("Values that find their place, left or right"), """
            { "kind": "structure", "title": "A search tree", "structure": { "type": "tree", "items": [ 8, 3, 10 ], "steps": [ { "add": 6 }, { "find": 6 } ] },
              "narration": "Smaller goes left, larger goes right. Six is added under three. And it is found again in three steps." }
            """);
        yield return new(N("Effects"), N("Old film"), N("Dust, scratches and an unsteady picture, for a story from long ago"), """
            { "kind": "card", "title": "It began in *1951*", "subtitle": "How we got here", "seconds": 6,
              "elements": [ { "type": "adjust", "effect": "film", "settings": { "dust": 1.4, "scratches": 1.2 } } ] }
            """);
        yield return new(N("Effects"), N("Old television"), N("Lines across, a round screen and a picture that will not keep still"), """
            { "kind": "card", "title": "Channel *four*", "subtitle": "Please stand by", "seconds": 5,
              "elements": [ { "type": "adjust", "effect": "tape", "settings": { "noise": 0.7 } }, { "type": "adjust", "effect": "tv" } ] }
            """);
        yield return new(N("Effects"), N("Glitch"), N("The picture breaks up for a moment as something goes wrong"), """
            { "kind": "card", "title": "Then it *stopped*", "seconds": 4,
              "elements": [ { "type": "adjust", "effect": "glitch", "at": 1.2, "until": 2.1, "enter": "none", "exit": "none", "settings": { "speed": 4, "size": 60 } } ] }
            """);
        yield return new(N("Effects"), N("A word that shines"), N("Soft light round the word that counts"), """
            { "kind": "card", "accentGlow": 1, "title": "Only *one* line changed", "seconds": 4,
              "elements": [ { "type": "adjust", "effect": "vignette" } ] }
            """);
        yield return new(N("Effects"), N("Embers from a title"), N("Small glowing embers rise from the letters"), """
            { "kind": "card", "accentGlow": 0.8, "title": "The server is *on fire*", "seconds": 5,
              "elements": [ { "type": "particles", "at": 0.8, "behind": true, "particles": { "kind": "embers", "of": "title", "amount": 3 } } ] }
            """);
        yield return new(N("Effects"), N("Snow"), N("Snow that falls softly behind the words, near and far"), """
            { "kind": "card", "title": "A quiet *winter* release", "seconds": 6,
              "elements": [ { "type": "particles", "behind": true, "particles": { "kind": "snow", "wind": 0.03 } } ] }
            """);
        yield return new(N("Effects"), N("Rain and fog"), N("Rain, with fog low over the ground"), """
            { "kind": "card", "title": "When the *cloud* goes down", "seconds": 6,
              "elements": [ { "type": "particles", "behind": true, "y": 0.85, "height": 0.4, "width": 1.2, "particles": { "kind": "fog", "amount": 1.2 } },
                            { "type": "particles", "behind": true, "particles": { "kind": "rain", "wind": -0.15 } } ] }
            """);
        yield return new(N("Effects"), N("A page turns"), N("The scene before turns over like the page of a book"), """
            { "kind": "card", "transition": "page", "chapter": "The next page", "title": "The *next* page", "subtitle": "Chapter two", "seconds": 4 }
            """);
        yield return new(N("In 3D"), N("A title with depth"), N("Words as shapes of metal, in the light of a studio, letter by letter"), """
            { "kind": "solid", "narration": "Binary search. Look in the middle first.",
              "solid": { "look": "realistic", "around": "studio", "camera": { "from": "front" }, "shapes": [ { "shape": "text", "text": "Binary Search", "name": "title", "letters": "one by one", "material": "metal", "color": "#E8B65A" } ],
                         "steps": [ { "at": 2.2, "camera": { "circle": 14 }, "seconds": 3.5 } ] } }
            """);
        yield return new(N("In 3D"), N("Built up by a line"), N("A bright line runs up, and what it passes is there"), """
            { "kind": "solid", "title": "Three parts of a system", "narration": "Here are the parts. The server comes first. Then comes the disk. And the cloud is built last.",
              "solid": { "shapes": [ { "shape": "server", "label": "Server" }, { "shape": "disk", "label": "Disk" }, { "shape": "cloud", "label": "Cloud" } ],
                         "steps": [ { "build": "server" }, { "build": "disk" }, { "build": "cloud" } ] } }
            """);
        yield return new(N("In 3D"), N("Cartoon"), N("Bands of light and dark, with bold lines round everything"), """
            { "kind": "solid", "title": "Four shapes", "narration": "Four shapes stand in a row. The ball is the only one that can roll every way.",
              "solid": { "look": "cartoon", "shapes": [ { "shape": "cube", "color": "c1" }, { "shape": "sphere", "color": "c4" }, { "shape": "cone", "color": "c3" }, { "shape": "torus", "color": "c2" } ], "steps": [ { "lit": "sphere" } ] } }
            """);
        yield return new(N("In 3D"), N("Materials"), N("Wood, marble, brick and frosted glass, in the light of a window"), """
            { "kind": "solid", "title": "What it is made of", "narration": "Every shape is made of something else. Wood has grain. Marble has veins. And through frosted glass you only guess what is behind.",
              "solid": { "around": "window", "shapes": [ { "shape": "cube", "texture": "wood", "label": "Wood" }, { "shape": "sphere", "texture": "marble", "material": "plastic", "label": "Marble" }, { "shape": "cylinder", "texture": "brick", "label": "Brick" }, { "shape": "cube", "name": "glass", "material": "frosted", "label": "Frosted glass" } ],
                         "steps": [ { "lit": "cube" }, { "lit": "sphere" }, { "lit": "glass" } ] } }
            """);
        yield return new(N("In 3D"), N("Two people"), N("One takes a parcel and gives it to the other, who says thank you"), """
            { "kind": "solid", "title": "Special delivery", "narration": "This parcel is for you, Tom. Thank you!",
              "solid": { "characters": { "ann": { "hair": "bun" }, "tom": { "rig": "sample:kid" } }, "shapes": [ { "shape": "box", "name": "parcel", "size": [0.28, 0.2, 0.2], "at": [-0.45, -0.4, 0.1], "color": "#C79A62", "material": "paper" } ],
                         "steps": [ { "do": "hold", "prop": "parcel", "at": 0.4 }, { "do": "give", "prop": "parcel", "target": "tom" }, { "who": "tom", "do": "feel", "feel": "happy" } ] } }
            """);
        yield return new(N("In 3D"), N("A short dance"), N("A recorded movement, taken up by a grown person and a child"), """
            { "kind": "solid", "title": "Time for a break", "seconds": 9,
              "solid": { "characters": { "ann": { "view": "front", "feel": "happy" }, "tom": { "rig": "sample:kid", "view": "front", "feel": "happy" } },
                         "steps": [ { "at": 0.3, "do": "motion", "file": "sample:dance", "seconds": 7 }, { "together": true, "who": "tom", "do": "motion", "file": "sample:dance", "mirror": true, "seconds": 7 } ] } }
            """);
        yield return new(N("In 3D"), N("A walk with the dog"), N("A person and a dog walk side by side; the dog sits down and wags its tail"), """
            { "kind": "solid", "title": "Out for a walk", "narration": "Every morning they go for a walk. Good dog!",
              "solid": { "characters": { "ann": { "at": [-1.5, 0.4], "hair": "ponytail", "wears": [ "scarf" ] }, "rex": { "rig": "sample:dog", "at": [-1.2, -0.5], "facing": "right" } },
                         "steps": [ { "at": 0.3, "do": "walk", "to": [0.3, 0.4] }, { "together": true, "who": "rex", "do": "walk", "to": [0.7, -0.5] }, { "who": "rex", "do": "sit" }, { "who": "rex", "do": "wag" }, { "together": true, "do": "look", "target": "rex" } ] } }
            """);
        yield return new(N("In 3D"), N("They dance"), N("Two people meet, take each other by the hand and dance a slow waltz"), """
            { "kind": "solid", "title": "May I have this dance?", "seconds": 13,
              "solid": { "characters": { "ben": { "at": [-0.9, 0], "feel": "happy" }, "ann": { "at": [0.5, 0], "hair": "ponytail", "wears": [ "skirt" ], "feel": "happy", "colours": { "shirt": "#C2574B" } } },
                         "steps": [ { "at": 0.3, "do": "dance", "target": "ann", "seconds": 8 } ] } }
            """);
        yield return new(N("In 3D"), N("Hologram and glow"), N("A picture of light, beside a lamp that gets brighter"), """
            { "kind": "solid", "title": "Made of light", "narration": "The first one is only a picture of light. The second one is a lamp, and now it gets brighter.",
              "solid": { "shapes": [ { "shape": "server", "material": "hologram", "color": "#38BDF8", "label": "Hologram" }, { "shape": "sphere", "color": "#F5C23D", "glow": 0.4, "label": "Lamp" } ], "steps": [ { "set": { "sphere": { "glow": 1.4 } } } ] } }
            """);
        yield return new(N("Charts"), N("Chart"), N("Values that grow in, with one called out"), """
            { "kind": "chart", "title": "Lines read in a second", "chart": { "type": "bar", "labels": [ "One by one", "In blocks" ], "series": [ { "name": "Lines", "values": [ 210, 860 ] } ] },
              "narration": "One by one we read two hundred and ten lines. In blocks it is four times as many." }
            """);
    }

    /// <summary>One of each kind of scene that is kept in one place: its own example, with its first sentence of help as the words.</summary>
    private static IEnumerable<GalleryScene> Kinds()
    {
        foreach (var family in SceneFamilies.All)
        {
            var scene = new JsonObject { ["kind"] = family.Name, ["title"] = Named(family.Kind), ["narration"] = Told(family.Kind) };
            scene[family.Name] = JsonNode.Parse(family.Example);
            yield return new(N("More kinds of scene"), Named(family.Kind), family.Summary, scene.ToJsonString());
        }
    }

    private static string Named(SceneKind kind) => kind switch
    {
        SceneKind.Bits => N("Bits and bytes"), SceneKind.Pipeline => N("Build and release"), SceneKind.Services => N("Services and messages"), SceneKind.Dashboard => N("Dashboard"),
        SceneKind.Editor => N("Code editor"), SceneKind.History => N("Version control"), SceneKind.Table => N("Table of data"), SceneKind.Network => N("Computers and networks"),
        SceneKind.Lanes => N("Threads and time"), SceneKind.Cache => N("Memory pages and caches"), SceneKind.Chemistry => N("Chemistry"), SceneKind.Logic => N("Truth table and gates"),
        SceneKind.Geometry => N("Geometry"), SceneKind.Automaton => N("State machine that reads"), SceneKind.Solid => N("Shapes in 3D"), _ => kind.ToString(),
    };

    private static string Told(SceneKind kind) => kind switch
    {
        SceneKind.Bits => "A number is kept as bits. One of them is turned over, and the number is another one.",
        SceneKind.Pipeline => "Every change is built. Then it is tested. Then it goes out.",
        SceneKind.Services => "The phone asks the web server. The web server asks for the orders. And the answer comes back.",
        SceneKind.Dashboard => "One look at the numbers says how the day goes.",
        SceneKind.Editor => "We run the program line by line. Look at the value as it changes.",
        SceneKind.History => "We start a repository. And we keep the first version.",
        SceneKind.Table => "Each row is a customer. A new one is added.",
        SceneKind.Network => "The laptop sends a message to the server. Look at what is around it. Then it goes on its way.",
        SceneKind.Lanes => "Two threads read the same number. Both add one. And one of the changes is lost.",
        SceneKind.Cache => "The program asks for a page. Some are in memory. Others have to be brought in first.",
        SceneKind.Chemistry => "We count the atoms on both sides. One number changes at a time, until both sides are the same.",
        SceneKind.Logic => "Each part of the sentence is true or false. We work it out row by row. The last column is the answer.",
        SceneKind.Geometry => "We start with the corners. Then we draw the sides. The rest follows from them.",
        SceneKind.Automaton => "The machine reads one sign at a time. Each sign takes it to another state. It accepts when it ends in the right one.",
        SceneKind.Solid => "Here is the shape. The camera goes round it. Every side can be seen.",
        _ => "Look at what happens. Step by step.",
    };
}
