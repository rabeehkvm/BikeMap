using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BikeNav.Core;

public enum AlertKind { Call, MissedCall, Message, Reminder, End }

/// <summary>Who and which app. Message text is never read, stored or sent.</summary>
public record PhoneAlert(AlertKind Kind, string Name = "", string App = "");

/// <summary>Decides which Android notifications go to the bike display.</summary>
public class AlertFilter
{
    string? _callKey;
    readonly Dictionary<string, long> _seen = [];

    /// <param name="ringing">True for an incoming call, false for one that was answered or dialled.</param>
    /// <param name="when">The notification's own time. Android posts the same notification again for small changes.</param>
    public PhoneAlert? Posted(string key, string? category, string? title, string app, bool ringing, bool isGroupSummary, long when)
    {
        if (category == "call")
        {
            if (ringing)
            {
                if (key == _callKey) return null;
                _callKey = key;
                return new PhoneAlert(AlertKind.Call, title ?? "");
            }
            return key == _callKey ? EndCall() : null;
        }
        AlertKind? kind = category switch
        {
            "missed_call" => AlertKind.MissedCall,
            "msg" or "email" => AlertKind.Message,
            "reminder" or "event" => AlertKind.Reminder,
            _ => null,
        };
        if (kind is null || isGroupSummary || string.IsNullOrWhiteSpace(title)) return null;
        if (_seen.TryGetValue(key, out var last) && last == when) return null;
        if (_seen.Count > 200) _seen.Clear();
        _seen[key] = when;
        return new PhoneAlert(kind.Value, title, app);
    }

    public PhoneAlert? Removed(string key)
    {
        _seen.Remove(key);
        return key == _callKey ? EndCall() : null;
    }

    PhoneAlert EndCall()
    {
        _callKey = null;
        return new PhoneAlert(AlertKind.End);
    }
}

public static class AlertPacket
{
    static readonly JsonSerializerOptions Raw = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Tells the display that this is an iPhone, so it reads calls and messages from iOS itself.</summary>
    public static byte[] IPhoneHello => Encoding.UTF8.GetBytes("{\"k\":\"ios\"}\n");

    /// <summary>One JSON line, at most 180 bytes.</summary>
    public static byte[] Encode(PhoneAlert a)
    {
        var o = new JsonObject
        {
            ["k"] = a.Kind switch
            {
                AlertKind.Call => "call", AlertKind.MissedCall => "missed", AlertKind.Message => "msg", AlertKind.Reminder => "remind", _ => "end",
            },
        };
        if (a.App != "") o["a"] = Cut(a.App, 20);
        var name = a.Name;
        for (var bytes = 100; ; bytes -= 20)
        {
            if (name != "") o["n"] = Cut(name, bytes);
            var packet = Encoding.UTF8.GetBytes(o.ToJsonString(Raw) + "\n");
            if (packet.Length <= 180 || bytes <= 0) return packet; // only many escaped characters need a second try
        }
    }

    static string Cut(string text, int maxBytes)
    {
        var result = new StringBuilder();
        var used = 0;
        foreach (var r in text.EnumerateRunes())
        {
            if ((used += r.Utf8SequenceLength) > maxBytes) break;
            result.Append(r.ToString());
        }
        return result.ToString();
    }
}
