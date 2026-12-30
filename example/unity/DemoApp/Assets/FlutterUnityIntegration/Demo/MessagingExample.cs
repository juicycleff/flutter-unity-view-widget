using System.IO;
using FlutterUnityIntegration;
using UnityEngine;

/// <summary>
/// Shows every way to exchange data with Flutter. Add it to a game object with the name 'Example'.
/// </summary>
public class MessagingExample : FlutterBehaviour
{
    // controller.callMethod('Example', 'moveTo', {'x': 1, 'y': 0, 'z': 2.5});
    [FlutterMethod("moveTo")]
    private void MoveTo(Vector3 position)
    {
        transform.position = position;
        SendToFlutter("moved", position);
    }

    // controller.callMethod('Example', 'setColor', '#ff8800');
    [FlutterMethod("setColor")]
    private void SetColor(Color color)
    {
        var target = GetComponent<Renderer>();
        if (target != null) target.material.color = color;
    }

    // Call this for every change of a slider, Unity uses 30 of them per second and always the last one.
    [FlutterMethod("setSize", MaxPerSecond = 30)]
    private void SetSize(float size)
    {
        transform.localScale = Vector3.one * size;
    }

    // controller.callMethod('Example', 'loadGame', bytes); with a Uint8List, for example from a file.
    // The same works for a picture, with ImageConversion.LoadImage in Unity.
    [FlutterMethod("loadGame")]
    private void LoadGame(byte[] saved)
    {
        using (var reader = new BinaryReader(new MemoryStream(saved)))
        {
            transform.position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        }
    }

    // The answer is a 'saved' event, of which event.data is a Uint8List.
    [FlutterMethod("saveGame")]
    private void SaveGame()
    {
        using (var stream = new MemoryStream())
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(transform.position.x);
            writer.Write(transform.position.y);
            writer.Write(transform.position.z);
            SendBytesToFlutter("saved", stream.ToArray());
        }
    }

    // Flutter answers this with event.reply('Ada').
    [ContextMenu("Ask Flutter for the name of the player")]
    public void AskName()
    {
        RequestFromFlutter<string>("getPlayerName", null,
            playerName => Debug.Log($"The player is {playerName}"),
            error => Debug.LogWarning($"Playing without a name: {error}"));
    }

    private void Update()
    {
        if (!transform.hasChanged) return;
        transform.hasChanged = false;
        // At most one of these waits for the next frame, older ones are replaced.
        SendLatestToFlutter("transform", new FlutterTransform(transform));
    }
}
