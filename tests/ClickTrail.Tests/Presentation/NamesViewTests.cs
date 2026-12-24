using System.IO;
using System.Windows;
using ClickTrail.Core.Editing;
using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Text;
using ClickTrail.Presentation;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Presentation.Views;
using Prism.DryIoc;
using Prism.Ioc;
using Xunit;

namespace ClickTrail.Tests.Presentation;

/// <summary>The window with the names of programs, and the names in the open guide.</summary>
public sealed class NamesViewTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeFiles _files = new();
    private readonly NamingProfiles _kept;

    public NamesViewTests() => _kept = new NamingProfiles(Path.Combine(_dir.Path, "names"));
    public void Dispose() => _dir.Dispose();

    private static RecordedStep Step(int number, ActionKind action, string program, string? keys = null, string? target = null)
    {
        var step = new RecordedStep { Number = number, Action = action, ProcessName = program, ApplicationName = program == "orders" ? "Order Desk" : "Example Editor", KeyChord = keys, TargetName = target };
        step.Description = StepText.Describe(step);
        return step;
    }

    private static RecordingSession Guide()
    {
        var guide = new RecordingSession();
        guide.Steps.AddRange(new[] { Step(1, ActionKind.LeftClick, "orders", target: "Text1"), Step(2, ActionKind.KeyPress, "orders", "F6"), Step(3, ActionKind.KeyPress, "editor", "Ctrl+S"), Step(4, ActionKind.LeftClick, "orders", target: "Print") });
        return guide;
    }

    private static NamingProfile Orders => new()
    {
        Name = "Order Desk", Programs = new[] { "orders" }, Shortcuts = new Dictionary<string, string> { ["F6"] = "book the order", ["Ctrl+B, 1"] = "open the first book" },
        Controls = new Dictionary<string, string> { ["Text1"] = "Customer number", ["cmdOK"] = "OK" }, Tables = new TableNaming { Headings = 20, Columns = new[] { new TableColumn("Customer", 120), new TableColumn("Amount due", 80) } },
    };

    [Fact]
    public void Names_are_typed_checked_and_kept()
    {
        var w = new NamesViewModel(_kept, _files, Guide());
        Assert.True(w.IsEmpty);
        Assert.False(w.HasChosen);
        Assert.False(w.RemoveCommand.CanExecute());
        w.AddCommand.Execute();
        // It begins with the program that the open guide shows most.
        Assert.Equal(("Order Desk", "orders"), (w.Chosen!.Name, w.Chosen.Programs));
        w.Chosen.Shortcuts = "F6 book the order";
        w.SaveCommand.Execute();
        Assert.Contains("equals sign", w.Status);
        Assert.False(w.Decided);
        w.Chosen.Shortcuts = "F6 = book the order";
        w.Chosen.Controls = "Text1 = Customer number";
        w.Chosen.CellsByPlace = true;
        w.Chosen.RowHeight = "high";
        w.SaveCommand.Execute();
        Assert.Contains("whole numbers", w.Status);
        w.Chosen.RowHeight = "18";
        w.Chosen.Columns = "Customer";
        w.SaveCommand.Execute();
        Assert.Contains("with its width", w.Status);
        w.Chosen.Columns = "Customer 120, Amount due 80";
        w.Chosen.Tables = "lstOrders; Sheet";

        // A second one: the guide's other program.
        w.AddCommand.Execute();
        Assert.Equal("editor", w.Chosen.Programs);
        w.Chosen.Programs = "";
        w.Chosen = w.Rows[0];
        w.SaveCommand.Execute();
        Assert.Contains("which program", w.Status);
        Assert.Same(w.Rows[1], w.Chosen); // where the mistake is
        w.RemoveCommand.Execute();
        Assert.Same(w.Rows[0], w.Chosen);
        bool closed = false;
        w.DecidedNow += (_, _) => closed = true;
        w.SaveCommand.Execute();
        Assert.True(w.Decided && closed);
        var kept = Assert.Single(_kept.All(out _));
        Assert.Equal("Customer number", kept.Controls["Text1"]);
        Assert.Equal((18, 2, "lstOrders,Sheet"), (kept.Tables!.Rows, kept.Tables.Columns.Count, string.Join(",", kept.Tables.Controls)));

        // Opened again, everything stands there as it was typed.
        var again = Assert.Single(new NamesViewModel(_kept, _files).Rows);
        Assert.Equal(("F6 = book the order", "Customer 120, Amount due 80", "18", "", "lstOrders, Sheet"), (again.Shortcuts, again.Columns, again.RowHeight, again.Headings, again.Tables));
    }

    [Fact]
    public void Names_go_into_a_file_and_come_from_one()
    {
        _kept.Replace(new[] { Orders });
        File.WriteAllText(Path.Combine(_kept.Folder, "broken.names.json"), "{");
        var w = new NamesViewModel(_kept, _files);
        Assert.Contains("could not be read", w.Status);
        Assert.False(w.HasGuide);
        var file = Path.Combine(_dir.Path, "for others.names.json");
        _files.SaveFilePath = file;
        w.GiveCommand.Execute();
        Assert.Contains("for others.names.json", w.Status);
        Assert.Equal(Orders.ToJson(), NamingProfiles.Read(file).ToJson());
        _files.OpenPath = file;
        w.TakeCommand.Execute();
        Assert.Equal(2, w.Rows.Count);
        _files.OpenPath = Path.Combine(_kept.Folder, "broken.names.json");
        w.TakeCommand.Execute();
        Assert.Contains("holds no names", w.Status);
        Assert.Equal(2, w.Rows.Count);
    }

    private sealed class Person : INamesUi
    {
        public Action<NamesViewModel> Does = w => w.SaveCommand.Execute();
        public bool Show(NamesViewModel names) { Does(names); return names.Decided; }
    }

    [Fact]
    public async Task The_open_guide_gets_the_names_and_undo_takes_them_out()
    {
        var (rec, person, messages) = (new FakeRecordingService(), new Person(), new FakeMessages());
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "sessions"));
        var vm = new RecorderViewModel(rec, new InMemorySettingsService(), new FakeExporter(), store, new FakeCapture(), new FakeCommentUi(), messages, _files, new FakeDialogs(), new NullShell(),
            new FakeClock(), new FakeOverlay(), new FakeEditor(), new FakeEditUi(), new ReviewEditor(store), names: _kept, namesUi: person);
        _kept.Replace(new[] { Orders });
        Assert.True(vm.NamesCommand.CanExecute());
        person.Does = w => { Assert.False(w.HasGuide); w.SaveCommand.Execute(); };
        Assert.True(vm.EditNames()); // without a guide only the names are kept

        await vm.StartAsync();
        Assert.False(vm.NamesCommand.CanExecute());
        await vm.StopAsync();
        var session = rec.Session!;
        store.Create(session);
        session.Steps.Clear();
        session.Steps.AddRange(Guide().Steps);
        session.Steps[2].Description = "Keep your work.";
        session.Steps[2].DescriptionEdited = true;
        person.Does = w => { Assert.True(w.HasGuide); w.UseInGuide = false; w.SaveCommand.Execute(); };
        Assert.True(vm.EditNames());
        Assert.Equal("Text1", session.Steps[0].TargetName);
        person.Does = w => w.SaveCommand.Execute();
        Assert.True(vm.EditNames());
        Assert.Equal(new[] { "User left-clicked “Customer number” in Order Desk", "User pressed F6 to book the order in Order Desk", "Keep your work.", "User left-clicked “Print” in Order Desk" },
            session.Steps.Select(s => s.Description));
        Assert.Equal("save", session.Steps[2].Command);
        vm.UndoCommand.Execute();
        Assert.Equal("User left-clicked “Text1” in Order Desk", session.Steps[0].Description);
        Assert.Empty(messages.Errors);
        person.Does = _ => { };
        Assert.False(vm.EditNames()); // cancelled
    }

    [Fact]
    public void The_app_records_with_the_names_that_are_kept()
    {
        var container = new DryIocContainerExtension();
        PresentationRegistrations.Register(container, _dir.Path);
        var make = container.Resolve<Func<StepNaming>>();
        Assert.Null(make().CommandOf("orders", "F6"));
        container.Resolve<NamingProfiles>().Replace(new[] { Orders });
        Assert.StartsWith(_dir.Path, container.Resolve<NamingProfiles>().Folder);
        Assert.Equal("book the order", make().CommandOf("orders", "F6"));
        // The recording asks for them when it starts.
        var service = Assert.IsType<RecordingService>(container.Resolve<IRecordingService>());
        Assert.Equal("book the order", service.NamesFor().CommandOf("orders", "F6"));
    }

    [Theory]
    [InlineData(ThemeVariant.ModernLight)]
    [InlineData(ThemeVariant.ModernDark)]
    [InlineData(ThemeVariant.Contrast)]
    [InlineData(ThemeVariant.Classic)]
    public void The_window_renders_in_every_theme(ThemeVariant variant) => StaTest.Run(() =>
    {
        if (Application.Current!.Resources.MergedDictionaries.Count == 0)
            Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(ThemeService.ControlsUri) });
        _kept.Replace(new[] { Orders, Orders with { Name = "Warehouse", Programs = new[] { "stock", "stock32" }, Tables = null } });
        var w = new NamesViewModel(_kept, _files, Guide());
        var view = new NamesView { DataContext = w };
        ReviewRenderingTests.Snapshot(variant, "names", 860, 600, view);
        view.DataContext = null;
        w.Chosen!.Columns = "Customer";
        w.SaveCommand.Execute();
        view = new NamesView { DataContext = w };
        ReviewRenderingTests.Snapshot(variant, "names-problem", 660, 560, view);
        view.DataContext = null;
        ReviewRenderingTests.Snapshot(variant, "names-empty", 860, 600, new NamesView { DataContext = new NamesViewModel(new NamingProfiles(Path.Combine(_dir.Path, "none")), _files) });
    });
}
