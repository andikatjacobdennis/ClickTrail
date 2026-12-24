using System.Text;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Privacy;

/// <summary>
/// The words that <see cref="AccountNames"/> goes by, in languages other than English. A page can be in any of them, whatever the language of
/// ClickTrail's windows is, so all of them are looked for. Accents are often lost when a screen is read, so they do not count.
/// </summary>
internal static class AccountWords
{
    /// <summary>"Account name", "Account number": what follows is always about somebody.</summary>
    internal static readonly string Exact = Pattern("""
        benutzername|benutzer-id|benutzerkennung|anmeldename|kontoname|kontonummer|konto-id|kontoinhaber|kontoinhaberin|kundenname|kundennummer|kunden-id|abonnementname|abonnement-id|abonnementnummer
        mandantenname|mandantennummer|mandanten-id|verzeichnisname|verzeichnis-id|organisationsname|organisations-id|projektname|projekt-id|projektnummer|arbeitsbereichsname|kostenstelle|rechnungsempfänger
        rechnung an|erstellt von|primäre domäne|standarddomäne

        nom d'utilisateur|nom de l'utilisateur|id utilisateur|id d'utilisateur|identifiant de connexion|nom de connexion|nom du compte|nom de compte|numéro du compte|numéro de compte|id du compte
        id de compte|identifiant du compte|titulaire du compte|propriétaire du compte|nom du client|numéro client|numéro de client|id client|identifiant client|nom de l'abonnement|id de l'abonnement
        id d'abonnement|numéro d'abonnement|nom du locataire|id du locataire|id de locataire|nom du répertoire|id du répertoire|nom de l'annuaire|nom de l'organisation|id de l'organisation|nom du projet
        id du projet|nom de l'espace de travail|centre de coûts|centre de coût|facturé à|créé par|domaine principal|domaine par défaut

        nombre de usuario|nombre del usuario|id de usuario|id del usuario|nombre de inicio de sesión|nombre de la cuenta|nombre de cuenta|número de la cuenta|número de cuenta|id de la cuenta|id de cuenta
        titular de la cuenta|propietario de la cuenta|nombre del cliente|número de cliente|número del cliente|id del cliente|id de cliente|nombre de la suscripción|nombre de suscripción|id de la suscripción
        id de suscripción|número de suscripción|nombre del inquilino|id del inquilino|id de inquilino|nombre del directorio|id del directorio|id de directorio|nombre de la organización|id de la organización
        id de organización|nombre del proyecto|id del proyecto|id de proyecto|nombre del espacio de trabajo|centro de costos|centro de costes|centro de coste|facturado a|facturar a|creado por
        dominio principal|dominio predeterminado

        nome de usuário|nome do usuário|nome de utilizador|nome do utilizador|id do usuário|id do utilizador|nome de login|nome da conta|número da conta|id da conta|titular da conta|proprietário da conta
        nome do cliente|número do cliente|código do cliente|id do cliente|nome da assinatura|número da assinatura|id da assinatura|nome do locatário|id do locatário|nome do diretório|id do diretório
        nome da organização|id da organização|nome do projeto|id do projeto|nome do espaço de trabalho|centro de custo|centro de custos|cobrado de|faturado para|criado por|domínio primário
        domínio principal|domínio padrão

        उपयोगकर्ता नाम|उपयोगकर्ता का नाम|उपयोगकर्ता आईडी|उपयोगकर्ता id|यूज़रनेम|यूज़र नेम|यूज़र आईडी|यूज़र id|लॉगिन नाम|खाता नाम|खाते का नाम|खाता संख्या|खाता नंबर|खाता आईडी|खाता id|खाताधारक
        खाते का स्वामी|ग्राहक नाम|ग्राहक का नाम|ग्राहक संख्या|ग्राहक आईडी|ग्राहक id|सदस्यता नाम|सदस्यता का नाम|सदस्यता आईडी|सदस्यता id|निर्देशिका नाम|निर्देशिका का नाम|संगठन नाम|संगठन का नाम
        संगठन आईडी|संगठन id|प्रोजेक्ट नाम|प्रोजेक्ट का नाम|प्रोजेक्ट आईडी|प्रोजेक्ट id|परियोजना का नाम|निर्माता
        """);

    /// <summary>"Account", "Directory": only with a colon, because menus say these words too.</summary>
    internal static readonly string Bare = Pattern("""
        konto|abrechnungskonto|abonnement|mandant|verzeichnis|organisation|kunde|kundin|benutzer|benutzerin|besitzer|besitzerin|eigentümer|eigentümerin|inhaber|inhaberin|anmeldung|arbeitsbereich
        compte|compte de facturation|locataire|annuaire|répertoire|client|cliente|utilisateur|utilisatrice|propriétaire|identifiant|espace de travail
        cuenta|cuenta de facturación|suscripción|inquilino|directorio|organización|usuario|usuaria|propietario|propietaria|titular|espacio de trabajo
        conta|conta de cobrança|conta de faturamento|assinatura|locatário|diretório|organização|usuário|usuária|utilizador|utilizadora|proprietário|proprietária|espaço de trabalho
        खाता|बिलिंग खाता|सदस्यता|निर्देशिका|संगठन|ग्राहक|उपयोगकर्ता|यूज़र|स्वामी|मालिक|कार्यस्थान
        """);

    /// <summary>"Signed in as".</summary>
    internal static readonly string As = Pattern("""
        angemeldet als|eingeloggt als|anmelden als|einloggen als
        connecté en tant que|connectée en tant que|connecté(e) en tant que|connecté comme|identifié en tant que|se connecter en tant que|session ouverte en tant que|session ouverte par
        conectado como|conectada como|sesión iniciada como|iniciado sesión como|iniciaste sesión como|iniciar sesión como|identificado como|has entrado como
        sessão iniciada como|iniciou sessão como|você entrou como|logado como|logada como|entrar como|fez login como
        """);

    /// <summary>In Hindi the name comes first: "Ada के रूप में साइन इन".</summary>
    internal static readonly string AsBehind = Pattern("के रूप में साइन इन|के रूप में साइन-इन|के रूप में लॉग इन|के रूप में लॉगिन|के नाम से साइन इन|के नाम से लॉग इन");

    /// <summary>What a portal writes in brackets behind such words.</summary>
    internal static readonly string Moved = Pattern("verschieben|ändern|bearbeiten|wechseln|déplacer|changer|modifier|mover|cambiar|editar|alterar|trocar|बदलें|संपादित करें");

    /// <summary>Other headings that stand where a name could be.</summary>
    internal static readonly string Labels = Pattern("""
        standort|status|zustand|typ|art|tarif|erstellt|aktualisiert|geändert|rolle|rollen|dienst|einstellungen|übersicht|eigenschaften|e-mail-adresse|telefon|telefonnummer|adresse|land|datum|uhrzeit|zeit
        betrag|preis|summe|gesamt|angebot|währung|tarif|gebiet
        emplacement|région|statut|état|forfait|étiquette|étiquettes|balises|créé|mis à jour|modifié|rôle|rôles|paramètres|détails|vue d'ensemble|aperçu|propriétés|courriel|adresse e-mail|téléphone
        numéro de téléphone|pays|heure|montant|prix|offre|devise
        ubicación|región|estado|tipo|etiqueta|etiquetas|creado|actualizado|modificado|rol|roles|función|servicio|configuración|ajustes|detalles|información general|resumen|propiedades|correo
        correo electrónico|teléfono|número de teléfono|dirección|país|fecha|hora|importe|monto|precio|oferta|moneda
        localização|local|região|plano|marcas|criado|atualizado|função|funções|papel|serviço|configurações|definições|detalhes|visão geral|propriedades|endereço de e-mail|telefone|número de telefone
        endereço|morada|data|valor|preço|moeda
        स्थान|क्षेत्र|स्थिति|प्रकार|प्लान|योजना|टैग|बनाया गया|अपडेट किया गया|भूमिका|भूमिकाएँ|सेवा|सेटिंग|सेटिंग्स|विवरण|अवलोकन|गुण|ईमेल|ईमेल पता|फ़ोन|फ़ोन नंबर|पता|देश|तारीख|दिनांक|समय|राशि|कीमत
        मूल्य|कुल|ऑफ़र|मुद्रा
        """);

    /// <summary>Values that say nothing about anybody.</summary>
    internal static readonly IReadOnlyList<string> Nobody = List("""
        kein|keine|keiner|keines|alle|neu|kostenlos|basis|testversion|aktiv|aktiviert|deaktiviert|ja|nein|ein|aus|an|wahr|falsch|unbekannt|standard|erforderlich|optional|text|zahl|persönlich|privat
        geschäftlich|unternehmen|freigegeben|global|alle konten|alle benutzer|alle abonnements|kein abonnement|nicht festgelegt|nicht angemeldet|gast|anonym|jeder|ich|sie|du|einstellungen|details|übersicht
        profil|kennwort|passwort|abmelden|anmelden|verwalten|ändern|bearbeiten|wechseln|hinzufügen|erstellen|auswählen|suchen|hilfe
        aucun|aucune|tous|toutes|nouveau|nouvelle|gratuit|essai|actif|activé|désactivé|oui|non|vrai|faux|inconnu|par défaut|requis|obligatoire|facultatif|texte|nombre|personnel|professionnel|entreprise
        équipe|partagé|tous les comptes|tous les utilisateurs|aucun abonnement|non défini|non connecté|invité|anonyme|tout le monde|moi|vous|paramètres|détails|vue d'ensemble|mot de passe|se déconnecter
        déconnexion|se connecter|connexion|gérer|modifier|changer|ajouter|créer|sélectionner|rechercher|aide|nom|type
        ninguno|ninguna|todos|todas|nuevo|nueva|gratis|gratuito|básico|estándar|prueba|activo|habilitado|deshabilitado|sí|no|verdadero|falso|desconocido|predeterminado|obligatorio|opcional|texto|número
        personal|empresa|equipo|compartido|todas las cuentas|todos los usuarios|ninguna suscripción|sin suscripción|sin definir|no conectado|invitado|anónimo|todo el mundo|yo|usted|tú|configuración|ajustes
        detalles|información general|perfil|contraseña|cerrar sesión|iniciar sesión|administrar|cambiar|editar|agregar|añadir|crear|seleccionar|buscar|ayuda|nombre|tipo
        nenhum|nenhuma|novo|nova|padrão|teste|ativo|habilitado|desabilitado|sim|não|verdadeiro|desconhecido|obrigatório|pessoal|equipe|equipa|compartilhado|partilhado|todas as contas|todos os usuários
        nenhuma assinatura|sem assinatura|não definido|não conectado|convidado|anônimo|todo mundo|eu|você|configurações|definições|detalhes|visão geral|senha|palavra-passe|sair|entrar|gerenciar|gerir|alterar
        adicionar|criar|selecionar|pesquisar|ajuda|nome
        कोई नहीं|सभी|नया|नई|निःशुल्क|मुफ़्त|मानक|परीक्षण|सक्रिय|सक्षम|अक्षम|हाँ|नहीं|चालू|बंद|अज्ञात|डिफ़ॉल्ट|आवश्यक|वैकल्पिक|व्यक्तिगत|टीम|साझा|सभी खाते|सभी उपयोगकर्ता|सेट नहीं है|साइन इन नहीं है|अतिथि
        अनाम|मैं|आप|सेटिंग|सेटिंग्स|विवरण|अवलोकन|प्रोफ़ाइल|पासवर्ड|साइन आउट|साइन इन|लॉग आउट|लॉग इन|प्रबंधित करें|बदलें|संपादित करें|जोड़ें|बनाएँ|चुनें|खोजें|सहायता|नाम|प्रकार
        """);

    /// <summary>How a line begins that asks for a name. Words that are also people's names ("Das", "Ma", "Vos") are left out.</summary>
    internal static readonly string Asking = Pattern("""
        auswählen|wählen|wähle|eingeben|geben|bitte|suchen|filtern|hinzufügen|erstellen|ihr|ihre|ihren|dein|deine|deinen|mein|meine|dieser|diese|dieses|eine|einen
        sélectionnez|sélectionner|choisissez|choisir|entrez|entrer|saisissez|saisir|rechercher|filtrer|ajouter|créer|veuillez|votre|cette
        seleccione|selecciona|seleccionar|elija|elige|elegir|escriba|escribe|introduzca|introduce|ingrese|ingresa|buscar|filtrar|agregar|añadir|crear|por favor|este|esta
        selecione|selecionar|escolha|escolher|digite|insira|informe|pesquisar|adicionar|criar|minha
        कृपया|आपका|आपकी|आपके|अपना|अपनी|अपने|मेरा|मेरी|यह
        """);

    /// <summary>How a line ends that asks for a name: in Hindi and German the verb comes last.</summary>
    internal static readonly string AskingAtEnd = Pattern("चुनें|दर्ज करें|डालें|लिखें|खोजें|जोड़ें|बनाएँ|auswählen|eingeben|suchen|hinzufügen|erstellen");

    /// <summary>Lines of an account's menu that stand next to an address and are no names.</summary>
    internal static readonly string Menu = Pattern("""
        anmelden|abmelden|anmeldung|konto|konten|profil|einstellungen|kennwort|passwort|sicherheit|abrechnung|verwalten|wechseln|ändern|anzeigen|bearbeiten|hinzufügen|hilfe|kontakt|senden|antworten|einladen
        kopieren|betreff|adresse|rolle|verzeichnis|datenschutz|bedingungen|sprache|design|benachrichtigung|benachrichtigungen|gesendet|neu|oder|mit|weiter|willkommen|hallo
        se connecter|se déconnecter|connexion|déconnexion|compte|comptes|paramètres|préférences|mot de passe|sécurité|facturation|gérer|changer|modifier|afficher|voir|ajouter|aide|assistance|envoyer|répondre
        inviter|copier|objet|rôle|statut|annuaire|confidentialité|conditions|langue|thème|envoyé|nouveau|ou|avec|continuer|bienvenue|bonjour
        iniciar sesión|cerrar sesión|cuenta|cuentas|perfil|configuración|ajustes|preferencias|contraseña|seguridad|facturación|administrar|cambiar|ver|editar|agregar|añadir|ayuda|soporte|contacto|correo|enviar
        responder|invitar|copiar|para|asunto|dirección|rol|estado|directorio|privacidad|términos|idioma|tema|notificaciones|enviado|nuevo|con|continuar|bienvenido|bienvenida|hola
        entrar|sair|conta|contas|configurações|definições|preferências|senha|palavra-passe|segurança|cobrança|faturamento|gerenciar|gerir|trocar|alterar|adicionar|ajuda|suporte|contato|convidar|assunto
        endereço|função|diretório|privacidade|termos|notificações|novo|ou|com|continuar|bem-vindo|bem-vinda|olá
        साइन इन|साइन आउट|लॉग इन|लॉग आउट|खाता|खाते|प्रोफ़ाइल|सेटिंग|सेटिंग्स|पासवर्ड|सुरक्षा|बिलिंग|प्रबंधित करें|बदलें|देखें|संपादित करें|जोड़ें|सहायता|मदद|संपर्क|ईमेल|भेजें|जवाब दें|आमंत्रित करें|कॉपी करें|से|को
        विषय|पता|भूमिका|स्थिति|निर्देशिका|गोपनीयता|शर्तें|भाषा|थीम|सूचनाएँ|भेजा गया|नया|या|जारी रखें|स्वागत|नमस्ते
        """);

    private static IReadOnlyList<string> List(string words) =>
        words.Split(['|', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>One of the phrases, the longest first; with and without its accents, and with either kind of apostrophe.</summary>
    private static string Pattern(string phrases) => string.Join('|', List(phrases).OrderByDescending(p => p.Length).Select(Loosely));

    private static string Loosely(string phrase)
    {
        var made = new StringBuilder();
        foreach (char c in phrase.Normalize(NormalizationForm.FormC))
            made.Append(c switch
            {
                ' ' => "[ ]",
                '-' => "[ -]?",
                '\'' => "['’]",
                'ß' => "(?:ß|ss)",
                // The dot under a letter of Hindi is often left out.
                '\u093C' => "\u093C?",
                _ when c.ToString().Normalize(NormalizationForm.FormD) is { Length: > 1 } parts && char.IsAsciiLetter(parts[0]) => $"[{c}{parts[0]}]",
                _ => Regex.Escape(c.ToString()),
            });
        return made.ToString();
    }
}
