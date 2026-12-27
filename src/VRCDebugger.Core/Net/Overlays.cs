using System.Text;
using System.Text.Json;

namespace VRCDebugger.Net;

/// <summary>Where each overlay program listens, and the messages it understands.</summary>
public static class Overlays
{
    public const string XsOverlayAddress = "ws://127.0.0.1:42070/?client=VRCDebugger";
    public const string OvrToolkitAddress = "ws://127.0.0.1:11450/api";

    /// <summary>Both APIs want the payload as a string inside the message, so it is serialized twice.</summary>
    public static IEnumerable<byte[]> XsOverlay(OverlayNotification note, bool sound)
    {
        yield return Bytes(new
        {
            target = "xsoverlay",
            command = "SendNotification",
            jsonData = JsonSerializer.Serialize(new
            {
                type = 1,
                title = note.Title,
                content = note.Content,
                timeout = 3f,
                height = 110f,
                opacity = 1f,
                volume = 0.7f,
                audioPath = sound ? "default" : "",
                icon = "default",
                sourceApp = "VRC Debugger",
            }),
        });
    }

    /// <summary>
    /// The pop-up in view, and optionally one on the wrist. Wrist notifications stay until the wearer
    /// closes them, so ordinary messages are never sent there.
    /// </summary>
    public static IEnumerable<byte[]> OvrToolkit(OverlayNotification note, bool wrist)
    {
        yield return Bytes(new
        {
            messageType = "SendNotification",
            json = JsonSerializer.Serialize(new { title = note.Title, body = note.Content, icon = OverlayIcon.Png }),
        });
        if (wrist && note.Notable)
            yield return Bytes(new
            {
                messageType = "SendWristNotification",
                json = JsonSerializer.Serialize(new { body = note.Title + " - " + note.Content.Replace('\n', ' ') }),
            });
    }

    private static byte[] Bytes(object message) => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message));
}
