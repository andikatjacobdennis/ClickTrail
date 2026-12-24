namespace ClickTrail.Core.Video;

/// <summary>What the answers of web servers mean: every status code that is in use, with its name and its meaning in plain words.</summary>
internal sealed record WebStatus(int Code, string Name, string Means)
{
    private static readonly Dictionary<int, WebStatus> Known = new WebStatus[]
    {
        new(100, "Continue", "go on and send the rest"), new(101, "Switching Protocols", "the connection goes on in another way"), new(102, "Processing", "it is still being worked on"),
        new(103, "Early Hints", "some headers first; the answer follows"),
        new(200, "OK", "it worked"), new(201, "Created", "something new was made"), new(202, "Accepted", "taken in; it is done later"), new(203, "Non-Authoritative Information", "it worked, with a changed copy"),
        new(204, "No Content", "it worked; there is nothing to send back"), new(205, "Reset Content", "it worked; empty the form"), new(206, "Partial Content", "here is the part you asked for"),
        new(207, "Multi-Status", "several things, each with its own status"), new(208, "Already Reported", "told before in this answer"), new(226, "IM Used", "only what has changed"),
        new(300, "Multiple Choices", "there are several; choose one"), new(301, "Moved Permanently", "it has a new address for good"), new(302, "Found", "for now it is at another address"),
        new(303, "See Other", "the result is at another address"), new(304, "Not Modified", "your kept copy is still good"), new(305, "Use Proxy", "ask through another server"),
        new(307, "Temporary Redirect", "for now, ask the same at another address"), new(308, "Permanent Redirect", "from now on, ask the same at its new address"),
        new(400, "Bad Request", "the request is written wrongly"), new(401, "Unauthorized", "say who you are first"), new(402, "Payment Required", "it has to be paid for"),
        new(403, "Forbidden", "you are not allowed to do this"), new(404, "Not Found", "there is nothing at this address"), new(405, "Method Not Allowed", "not with this method"),
        new(406, "Not Acceptable", "not in a format you take"), new(407, "Proxy Authentication Required", "say who you are to the server between"), new(408, "Request Timeout", "the request took too long to arrive"),
        new(409, "Conflict", "it clashes with what is there now"), new(410, "Gone", "it was here, and is gone for good"), new(411, "Length Required", "say how long the body is"),
        new(412, "Precondition Failed", "what you made a condition is not so"), new(413, "Content Too Large", "the body is too big"), new(414, "URI Too Long", "the address is too long"),
        new(415, "Unsupported Media Type", "the body is in a format it cannot read"), new(416, "Range Not Satisfiable", "it has no such part"), new(417, "Expectation Failed", "it cannot do what you expect"),
        new(421, "Misdirected Request", "this server is the wrong one to ask"), new(422, "Unprocessable Content", "well written, but the values make no sense"), new(423, "Locked", "someone has locked it"),
        new(424, "Failed Dependency", "something it needs has failed"), new(425, "Too Early", "it will not risk doing this twice"), new(426, "Upgrade Required", "use a newer way to connect"),
        new(428, "Precondition Required", "say which version you have changed"), new(429, "Too Many Requests", "slow down, and try again later"), new(431, "Request Header Fields Too Large", "the headers are too big"),
        new(451, "Unavailable For Legal Reasons", "the law does not allow it"),
        new(500, "Internal Server Error", "something went wrong in the server"), new(501, "Not Implemented", "the server cannot do this"), new(502, "Bad Gateway", "the server behind it gave a bad answer"),
        new(503, "Service Unavailable", "too busy, or closed for now"), new(504, "Gateway Timeout", "the server behind it did not answer in time"), new(505, "HTTP Version Not Supported", "it does not speak this version"),
        new(506, "Variant Also Negotiates", "the server is set up wrongly"), new(507, "Insufficient Storage", "there is no room to keep it"), new(508, "Loop Detected", "it goes round in a circle"),
        new(511, "Network Authentication Required", "sign in to the network first"),
    }.ToDictionary(s => s.Code);

    public static WebStatus? Of(int code) => Known.GetValueOrDefault(code);
    public static IReadOnlyCollection<int> Codes => Known.Keys;

    /// <summary>The colour, the sign and the words that go with its first digit.</summary>
    public (string Colour, string Icon, string Group) Look => (Code / 100) switch
    {
        1 => ("info", "info", "goes on"), 2 => ("good", "tick", "it worked"), 3 => ("violet", "arrow-right", "look elsewhere"), 4 => ("warn", "warning", "the asker's mistake"), _ => ("bad", "cross", "the server's mistake"),
    };

    /// <summary>Answers that never have a body.</summary>
    public bool Bare => Code < 200 || Code is 204 or 205 or 304;
}
