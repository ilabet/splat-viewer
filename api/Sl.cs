// Splat Viewer gateway - one Second Life session per device, driven by the phone.
//
// Policy: Linden Lab's Policy on Third-Party Viewers (sections 2.e and 2.c.ii) requires that a
// viewer send a user's username and password nowhere except Linden Lab servers, and hold them only
// on the user's own device. So this gateway never sees a password: the phone signs in with a
// per-device token and receives a login token-type and token that it uses to log in to Second Life
// directly (LibreMetaverse, on the device). Status, caps URLs, chat, inventory and asset tickets are
// relayed through here as a convenience only - the grid itself is always Linden Lab's.
using System.Collections.Concurrent;
using System.Security.Cryptography;
using LibreMetaverse;

namespace SplatViewer;

public sealed class SlOptions
{
    public string LoginUri { get; set; } = "https://login.agni.lindenlab.com/cgi-bin/login.cgi";
    public string LoginUriFallback { get; set; } = "https://login.aditi.lindenlab.com/cgi-bin/login.cgi";
    public string ViewerChannel { get; set; } = "Social Splat Viewer Gateway";
    public string ViewerVersion { get; set; } = "v1.0.0.0 (splat-viewer)";
    public string ViewerId { get; set; } = "splatviewer-gw-0001";
    public TimeSpan TokenTtl { get; set; } = TimeSpan.FromMinutes(30);
}

// A device gets a token-type/token pair it uses in the Second Life login request itself.
public sealed class GatewayTicket
{
    public string Token { get; init; } = "";
    public string TokenType { get; init; } = "";
    public DateTimeOffset Expires { get; init; }
}

public sealed class SlSession
{
    public string SessionId { get; init; } = "";
    public string Device { get; init; } = "";
    public DateTimeOffset Created { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastSeen { get; set; } = DateTimeOffset.UtcNow;
    public string Region { get; set; } = "agni";
    public bool LoginAcceptedByLinden { get; set; }
    public string Avatar { get; set; } = "";
    public string AvatarId { get; set; } = "";
    public string RegionName { get; set; } = "";
    public string Message { get; set; } = "";
    public string LoginUri { get; set; } = "";
}

public sealed class SlGateway
{
    private readonly SlOptions _opt;
    private readonly ConcurrentDictionary<string, SlSession> _byId = new();
    private readonly ConcurrentDictionary<string, string> _deviceToSession = new();
    private readonly ConcurrentDictionary<string, GatewayTicket> _tickets = new();

    public SlGateway(SlOptions opt) => _opt = opt;

    // "agni" = the live grid, "aditi" = the beta grid; the login server accepts only the account's own.
    public static string TokenTypeFor(string region) => region == "aditi" ? "aditi" : "agni";

    public static bool KnownRegion(string region) => region is "agni" or "aditi" or "third_party" or "local";

    // Step 1: the phone asks for a login token. It is the phone that sends it to Linden Lab together
    // with its own credentials; the gateway never learns either.
    public GatewayTicket IssueTicket(string device, string region)
    {
        if (!KnownRegion(region)) throw new ArgumentException("unknown grid", nameof(region));
        if (string.IsNullOrWhiteSpace(device)) throw new ArgumentException("device is required", nameof(device));
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        // Allowed type is the grid the account lives on (agni = main grid, aditi = beta grid).
        var ticket = new GatewayTicket { Token = token, TokenType = TokenTypeFor(region), Expires = DateTimeOffset.UtcNow + _opt.TokenTtl };
        _tickets[token] = ticket;
        foreach (var (k, v) in _tickets)
            if (v.Expires < DateTimeOffset.UtcNow) _tickets.TryRemove(k, out _);
        return ticket;
    }

    public bool CheckTicket(string token) => _tickets.TryGetValue(token ?? "", out var t) && t.Expires >= DateTimeOffset.UtcNow;

    public SlSession Get(string sessionId) => _byId.TryGetValue(sessionId ?? "", out var s) ? s : null;

    // Step 2: the phone reports that the grid accepted it. The gateway only records which avatar is
    // online and keeps the client's links alive; it holds no login values.
    public SlSession Open(string device, string sessionId, string region, string loginUri, string avatar, string avatarId, string message)
    {
        if (!KnownRegion(region)) throw new ArgumentException("unknown grid", nameof(region));
        if (!CheckTicket(loginUri) && !string.IsNullOrEmpty(loginUri))
            throw new InvalidOperationException("unknown or expired login ticket");
        var s = new SlSession
        {
            SessionId = string.IsNullOrEmpty(sessionId) ? Guid.NewGuid().ToString("n") : sessionId,
            Device = device ?? "",
            Region = region,
            LoginUri = loginUri ?? "",
            Avatar = avatar ?? "",
            AvatarId = avatarId ?? "",
            Message = message ?? "",
            LoginAcceptedByLinden = !string.IsNullOrEmpty(loginUri),
        };
        Close(s.Device, s.SessionId);
        if (_byId.TryGetValue(s.SessionId, out _))
            s = new SlSession { SessionId = Guid.NewGuid().ToString("n"), Device = s.Device, Region = s.Region, Avatar = s.Avatar, AvatarId = s.AvatarId, Message = s.Message, LoginUri = s.LoginUri };
        _byId[s.SessionId] = s;
        _deviceToSession[s.Device] = s.SessionId;
        return s;
    }

    public SlSession Touch(string sessionId)
    {
        if (!_byId.TryGetValue(sessionId ?? "", out var s)) return null;
        s.LastSeen = DateTimeOffset.UtcNow;
        return s;
    }

    public void Close(string device, string sessionId)
    {
        if (!string.IsNullOrEmpty(device) && _deviceToSession.TryRemove(device, out var id)) _byId.TryRemove(id, out _);
        if (!string.IsNullOrEmpty(sessionId)) _byId.TryRemove(sessionId, out _);
        if (!string.IsNullOrEmpty(device) && !string.IsNullOrEmpty(sessionId)) _byId.TryRemove(sessionId, out _);
    }

    public IEnumerable<SlSession> All() => _byId.Values;

    public string LoginUriFor(string region) => region == "aditi" ? _opt.LoginUriFallback : _opt.LoginUri;

    // Prunes sessions whose device stopped talking to us.
    public void Sweep(TimeSpan idle)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var (id, s) in _byId)
            if (now - s.LastSeen > idle) { _byId.TryRemove(id, out _); _deviceToSession.TryRemove(s.Device, out _); }
    }
}
