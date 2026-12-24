namespace ClickTrail.Core.Text;

/// <summary>What is printed on the keys of German, French, Spanish and Portuguese keyboards, and what people call them there.</summary>
internal static class KeysElsewhere
{
    private static readonly Dictionary<string, string> Names = new[]
    {
        ("CTRL", "STRG|STEUERUNG"),
        ("SHIFT", "UMSCHALT|UMSCH|HOCHSTELL|MAJ|MAYÚS|MAYUS|MAYÚSCULAS"),
        ("ENTER", "EINGABE|EINGABETASTE|ENTRÉE|ENTREE|INTRO|ENTRAR"),
        ("SPACE", "LEERTASTE|LEER|ESPACE|ESPACIO|ESPAÇO"),
        ("BACKSPACE", "RÜCKTASTE|RÜCK|RETOUR ARRIÈRE|RET. ARR.|RETROCESO"),
        ("ESC", "ÉCHAP|ECHAP"),
        ("DELETE", "ENTF|ENTFERNEN|SUPPR|SUPPRIMER|SUPR|SUPRIMIR|EXCLUIR"),
        ("INSERT", "EINFG|EINFÜGEN|INSER|INSERTAR|INSERIR"),
        ("HOME", "POS1|POS 1|DÉBUT|ORIGINE|INICIO|INÍCIO"),
        ("END", "ENDE|FIN|FIM"),
        ("PAGE UP", "BILD AUF|BILD HOCH|BILD↑|PAGE PRÉC.|PAGE PRÉC|PG PRÉC|RE PÁG|REPÁG"),
        ("PAGE DOWN", "BILD AB|BILD RUNTER|BILD↓|PAGE SUIV.|PAGE SUIV|PG SUIV|AV PÁG|AVPÁG"),
        ("LEFT", "LINKS|GAUCHE|IZQUIERDA|ESQUERDA|←"),
        ("RIGHT", "RECHTS|DROITE|DERECHA|DIREITA|→"),
        ("UP", "OBEN|NACH OBEN|HAUT|ARRIBA|PARA CIMA|↑"),
        ("DOWN", "UNTEN|NACH UNTEN|BAS|ABAJO|PARA BAIXO|↓"),
        ("MENU", "MENÜ|MENÚ"),
        ("PRINT SCREEN", "DRUCK|IMPR. ÉCRAN|IMPR ÉCRAN|IMPR PANT|IMP PANT"),
    }.SelectMany(k => k.Item2.Split('|').Select(name => (Name: name, Key: k.Item1))).ToDictionary(k => k.Name, k => k.Key, StringComparer.Ordinal);

    /// <summary>The name that ClickTrail has for a key, in capitals ("Umschalt" is "SHIFT"); null when the name is not one from elsewhere.</summary>
    public static string? Known(string key) => Names.GetValueOrDefault(key.Trim().ToUpperInvariant());
}
