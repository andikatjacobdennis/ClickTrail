using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Privacy;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>Names of accounts: after certain words in a text, by their place on a screen, and this computer's own.</summary>
[Collection("Own names")]
public sealed class AccountNamesTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly IReadOnlyList<string> _own = AccountNames.Own;
    public AccountNamesTests() => AccountNames.Own = Array.Empty<string>();
    public void Dispose() { AccountNames.Own = _own; _dir.Dispose(); }

    private static string Names(string text, AccountSearch how = AccountSearch.All) =>
        string.Join("|", SensitiveText.Find(text, accounts: how).Where(f => f.Kind == SensitiveKind.AccountName).Select(f => text.Substring(f.Start, f.Length)));

    [Theory]
    [InlineData("Signed in as Ada Example", "Ada Example")]
    [InlineData("You are signed in as Ada van der Berg and can go on.", "Ada van der Berg")]
    [InlineData("Logged in as: ada.example", "ada.example")]
    [InlineData("Subscription (move) : Contoso Production", "Contoso Production")]
    [InlineData("Subscription name: Contoso Production - Overview", "Contoso Production")]
    [InlineData("Click “Account: Ada Example” in “Portal”", "Ada Example")]
    [InlineData("Directory: CONTOSO (contoso.example)", "CONTOSO")]
    [InlineData("Account ID: 1234-5678-9012", "1234-5678-9012")]
    [InlineData("ada @ 1234-5678-9012", "ada @ 1234-5678-9012")]
    [InlineData("ada @ contoso-prod", "ada @ contoso-prod")]
    [InlineData("{ \"tenantName\": \"Contoso\", \"accountName\": \"contosostorage\" }", "Contoso|contosostorage")]
    [InlineData("User name: ada; Organisation: Contoso Ltd, Role: Owner", "ada|Contoso Ltd")]
    public void Names_after_certain_words_are_found(string text, string names) => Assert.Equal(names, Names(text));

    [Theory]
    [InlineData("Angemeldet als Ada Beispiel", "Ada Beispiel")]
    [InlineData("Sie sind angemeldet als Ada von der Aue und können weiterarbeiten.", "Ada von der Aue")]
    [InlineData("Benutzername: ada.beispiel", "ada.beispiel")]
    [InlineData("Konto: Contoso Produktion", "Contoso Produktion")]
    [InlineData("Abonnement (verschieben) : Contoso Test", "Contoso Test")]
    [InlineData("Kundennummer: 4711-0815", "4711-0815")]
    [InlineData("Connecté en tant que Ada Lefèvre", "Ada Lefèvre")]
    [InlineData("Nom d’utilisateur : ada.lefevre", "ada.lefevre")]
    [InlineData("Numero de compte : 12-345", "12-345")]
    [InlineData("Sesión iniciada como Ada de la Cruz", "Ada de la Cruz")]
    [InlineData("Nombre de la suscripción: Contoso Producción", "Contoso Producción")]
    [InlineData("Usuario: ada", "ada")]
    [InlineData("Você entrou como Ada dos Santos", "Ada dos Santos")]
    [InlineData("Nome da conta: Contoso Produção", "Contoso Produção")]
    [InlineData("Usuário: Das Gupta", "Das Gupta")]
    [InlineData("उपयोगकर्ता नाम: अदिति", "अदिति")]
    [InlineData("खाता: Contoso Production", "Contoso Production")]
    [InlineData("अदिति शर्मा के रूप में साइन इन किया गया", "अदिति शर्मा")]
    public void Names_are_found_after_the_words_of_other_languages(string text, string names) => Assert.Equal(names, Names(text));

    [Theory]
    [InlineData("Konto: Kostenlos")]
    [InlineData("Benutzername: Bitte eingeben")]
    [InlineData("Kundenname: Namen eingeben")]
    [InlineData("Wählen Sie das Konto und klicken Sie auf Speichern")]
    [InlineData("Konto: Einstellungen: Verzeichnis: Rolle")]
    [InlineData("Compte : Gratuit")]
    [InlineData("Nom du client : Saisissez un nom")]
    [InlineData("Cuenta: Todas las cuentas")]
    [InlineData("Usuario: Seleccione un usuario")]
    [InlineData("Conta: Configurações")]
    [InlineData("Usuário: Selecione um usuário")]
    [InlineData("खाता: सेटिंग")]
    [InlineData("उपयोगकर्ता नाम: अपना नाम दर्ज करें")]
    [InlineData("ग्राहक का नाम: नाम चुनें")]
    public void Other_words_of_other_languages_are_not_names(string text) => Assert.Equal("", Names(text));

    [Theory]
    [InlineData("Account: Free")]
    [InlineData("Subscription: All subscriptions")]
    [InlineData("User name: Enter your name")]
    [InlineData("Select the account and press Save")]
    [InlineData("Owner: …")]
    [InlineData("Account: Billing: Settings: Directory: Role")]
    [InlineData("function Account(user: string, owner: number) { return user; }")]
    [InlineData("The user opens the directory. The project name is chosen later.")]
    [InlineData("Accounts: 4, users: 12")]
    [InlineData("var userName = GetName(account);")]
    public void Other_words_are_not_names(string text) => Assert.Equal("", Names(text));

    [Fact]
    public void What_has_a_shape_of_its_own_is_told_as_that()
    {
        string text = "Signed in as ada@example.com, tenant ID: 3f2504e0-4f89-11d3-9a0c-0305e82c3301";
        Assert.Equal(new[] { SensitiveKind.Email, SensitiveKind.Identifier }, SensitiveText.Find(text).Select(f => f.Kind));
        // The number of an account is no phone number.
        Assert.Equal(SensitiveKind.AccountName, Assert.Single(SensitiveText.Find("Account ID: 1234-5678-9012")).Kind);
        Assert.Equal(SensitiveKind.Phone, Assert.Single(SensitiveText.Find("Call 1234-5678-9012")).Kind);
    }

    [Fact]
    public void This_computers_own_names_are_found_in_paths_and_titles_but_not_inside_other_words()
    {
        AccountNames.Own = AccountNames.Usable(new[] { "ada", "WORK-7Q2", "Ada Example", "admin", "pc", null, "  " });
        Assert.Equal(new[] { "ada", "WORK-7Q2", "Ada Example" }, AccountNames.Own);
        Assert.Equal("ada|WORK-7Q2", Names(@"C:\Users\ada\guide.md on WORK-7Q2, in Adana"));
        Assert.Equal("Ada Example", Names("Ada Example - Mail"));
        // In a program's code only these are looked for.
        Assert.Equal("ada", Names("account: Contoso // C:/Users/ada/", AccountSearch.OwnNames));
        Assert.Equal("", Names("account: Contoso, ada", AccountSearch.Off));
    }

    private static OcrLine Line(double y, params (string Text, int X)[] words) =>
        new(words.Select(w => new OcrWord(w.Text, new PixelRect(w.X, (int)y, w.Text.Length * 8, 14))).ToList());

    private static string On(params OcrLine[] lines) => string.Join("|", PrivacyScanner.FindInLines(lines).Where(f => f.Kind == SensitiveKind.AccountName).Select(f => f.Text));

    [Fact]
    public void Names_are_found_beside_and_under_the_words_that_announce_them()
    {
        // A label and its value in two columns, read as one line; the next column is left alone.
        Assert.Equal("Contoso Production", On(Line(10, ("Subscription", 20), ("name", 124), ("Contoso", 300), ("Production", 364), ("Location", 600), ("West", 740))));
        // The value under its label, and another label under it.
        Assert.Equal("ada.example", On(Line(10, ("User", 20), ("name", 60)), Line(32, ("ada.example", 20)), Line(54, ("Password", 20))));
        // The headings of a table: their values stand under them.
        Assert.Equal("Contoso|T-104", On(Line(10, ("Account", 20), ("name", 84), ("Customer", 300), ("ID", 372), ("Status", 600)), Line(32, ("Contoso", 20), ("T-104", 300), ("Active", 600))));
        // Menus say these words too.
        Assert.Equal("", On(Line(10, ("Account", 20)), Line(34, ("Billing", 20)), Line(58, ("Directory", 20)), Line(82, ("Users", 20))));
        Assert.Equal("", On(Line(10, ("Account", 20), ("name", 84), ("Status", 300)), Line(32, ("None", 20))));
    }

    [Fact]
    public void The_name_above_an_address_is_found_and_the_menu_round_it_is_not()
    {
        var corner = new[] { Line(8, ("Ada", 900), ("Example", 932)), Line(26, ("ada@example.com", 900)), Line(44, ("CONTOSO", 900)), Line(80, ("Sign", 900), ("out", 940)) };
        var found = PrivacyScanner.FindInLines(corner).ToList();
        Assert.Equal(new[] { SensitiveKind.Email, SensitiveKind.AccountName, SensitiveKind.AccountName }, found.Select(f => f.Kind));
        Assert.Equal(new[] { "Ada Example", "CONTOSO" }, found.Skip(1).Select(f => f.Text));
        Assert.Equal("", On(Line(8, ("Your", 900), ("account", 940)), Line(26, ("ada@example.com", 900)), Line(44, ("Sign", 900), ("out", 940))));
        // Far above it is a heading of the page.
        Assert.Equal("", On(Line(8, ("Contacts", 900)), Line(70, ("ada@example.com", 900))));
        Assert.DoesNotContain(PrivacyScanner.FindInLines(corner, accounts: false), f => f.Kind == SensitiveKind.AccountName);
    }

    [Fact]
    public async Task On_a_drawn_portal_page_names_ids_and_keys_are_found_and_the_rest_is_left()
    {
        var ocr = new SystemTextRecognizer();
        if (!ocr.IsAvailable) return;
        var path = Path.Combine(_dir.Path, "portal.png");
        var places = new Dictionary<string, Rect>();
        StaTest.Run(() =>
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 1600, 900));
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(20, 90, 160)), null, new Rect(0, 0, 1600, 56));
                void Text(string text, double x, double y, double size = 17, Brush? ink = null)
                {
                    var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, ink ?? Brushes.Black, 1.0);
                    dc.DrawText(ft, new Point(x, y));
                    places[text] = new Rect(x, y, ft.Width, ft.Height);
                }
                Text("Example Portal", 24, 14, 20, Brushes.White);
                Text("Ada Example", 1390, 4, 16, Brushes.White);
                Text("ada@example.com", 1390, 28, 16, Brushes.White);
                Text("Order Desk", 40, 90, 30);
                Text("Overview", 40, 160);
                Text("Settings", 40, 200);
                Text("Billing", 40, 240);
                Text("Subscription name", 300, 160);
                Text("Contoso Production", 560, 160);
                Text("Subscription ID", 300, 200);
                Text("3f2504e0-4f89-11d3-9a0c-0305e82c3301", 560, 200);
                Text("Location", 300, 240);
                Text("West Europe", 560, 240);
                Text("Status", 300, 280);
                Text("Running", 560, 280);
                Text("Signed in as Grace Example", 300, 360);
            }
            var rtb = new RenderTargetBitmap(1600, 900, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(visual);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using var fs = File.Create(path);
            enc.Save(fs);
        });
        var found = PrivacyScanner.FindInLines(await ocr.RecognizeAsync(path)).ToList();
        double Covered(string text)
        {
            var r = places[text];
            double all = 0;
            foreach (var (_, a, _) in found)
            {
                var part = Rect.Intersect(r, new Rect(a.X, a.Y, a.Width, a.Height));
                if (!part.IsEmpty) all += part.Width / r.Width;
            }
            return all;
        }
        foreach (var secret in new[] { "Ada Example", "ada@example.com", "Contoso Production", "3f2504e0-4f89-11d3-9a0c-0305e82c3301" }) Assert.True(Covered(secret) > 0.9, $"{secret}: only {Covered(secret):P0} is hidden. Found: {string.Join(", ", found)}");
        Assert.InRange(Covered("Signed in as Grace Example"), 0.35, 0.65);   // the name, not the words before it
        foreach (var other in new[] { "Example Portal", "Order Desk", "Overview", "Settings", "Billing", "Subscription name", "Location", "West Europe", "Status", "Running" }) Assert.True(Covered(other) < 0.05, $"{other} is hidden too: {string.Join(", ", found)}");
    }
}

[CollectionDefinition("Own names", DisableParallelization = true)]
public sealed class OwnNamesCollection { }
