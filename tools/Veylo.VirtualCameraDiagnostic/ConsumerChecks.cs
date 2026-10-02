using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

internal static class ConsumerChecks
{
    public static async Task<object> RunAsync(CancellationToken token)
    {
        var ffmpeg = Path.GetFullPath(".local/ffmpeg/ffmpeg.exe");
        using var receiver = new Process { StartInfo = new(ffmpeg) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true } };
        foreach (var argument in new[] { "-hide_banner", "-loglevel", "error", "-rtbufsize", "16M", "-f", "dshow", "-video_size", "1280x720",
            "-framerate", "30", "-i", "video=Veylo Camera", "-t", "3", "-an", "-vf", "scale=1:1", "-pix_fmt", "rgb24", "-f", "rawvideo", "pipe:1" })
            receiver.StartInfo.ArgumentList.Add(argument);
        receiver.Start();
        using var registration = token.Register(() => { try { if (!receiver.HasExited) receiver.Kill(true); } catch (InvalidOperationException) { } });
        var errors = receiver.StandardError.ReadToEndAsync(token);
        using var pixels = new MemoryStream();
        await receiver.StandardOutput.BaseStream.CopyToAsync(pixels, token);
        await receiver.WaitForExitAsync(token);
        var errorText = await errors;
        if (receiver.ExitCode != 0) throw new InvalidOperationException("DirectShow consumer failed: " + errorText);
        var bytes = pixels.ToArray(); var red = 0; var blue = 0;
        for (var i = 0; i + 2 < bytes.Length; i += 3)
        { if (bytes[i] > 200 && bytes[i + 2] < 30) red++; if (bytes[i + 2] > 200 && bytes[i] < 30) blue++; }
        if (red == 0 || blue == 0) throw new InvalidOperationException("DirectShow did not receive both synthetic colors.");
        var browser = await CheckBrowserAsync(token);
        return new { DirectShow = new { Frames = bytes.Length / 3, RedFrames = red, BlueFrames = blue }, Browser = browser };
    }
    private static async Task<JsonElement> CheckBrowserAsync(CancellationToken token)
    {
        var chrome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Google", "Chrome", "Application", "chrome.exe");
        if (!File.Exists(chrome)) throw new FileNotFoundException("Chrome is required for this optional browser check.", chrome);
        var profile = Path.GetFullPath(Path.Combine(".local", "virtual-camera-browser-" + Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(profile);
        var html = Path.Combine(AppContext.BaseDirectory, "camera-test.html");
        using var process = new Process { StartInfo = new(chrome) { UseShellExecute = false, CreateNoWindow = true } };
        foreach (var argument in new[] { "--headless=new", "--no-first-run", "--no-default-browser-check", "--disable-background-networking",
            "--disable-sync", "--remote-debugging-port=0", "--user-data-dir=" + profile, "--use-fake-ui-for-media-stream", new Uri(html).AbsoluteUri })
            process.StartInfo.ArgumentList.Add(argument);
        process.Start();
        try
        {
            var portFile = Path.Combine(profile, "DevToolsActivePort");
            string[] lines = [];
            while (lines.Length < 2 || !int.TryParse(lines[0], out _))
            {
                token.ThrowIfCancellationRequested();
                // Chrome creates this file before its short exclusive write has finished.
                try { if (File.Exists(portFile)) lines = await File.ReadAllLinesAsync(portFile, token); }
                catch (IOException) { lines = []; }
                if (lines.Length < 2) await Task.Delay(100, token);
            }
            using var client = new HttpClient();
            JsonElement page = default;
            while (page.ValueKind == JsonValueKind.Undefined)
            {
                using var pages = JsonDocument.Parse(await client.GetStringAsync($"http://127.0.0.1:{lines[0]}/json/list", token));
                foreach (var item in pages.RootElement.EnumerateArray())
                    if (item.GetProperty("type").GetString() == "page") { page = item.Clone(); break; }
                if (page.ValueKind == JsonValueKind.Undefined) await Task.Delay(100, token);
            }
            using var socket = new ClientWebSocket();
            await socket.ConnectAsync(new Uri(page.GetProperty("webSocketDebuggerUrl").GetString()!), token);
            var id = 0;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                var command = JsonSerializer.SerializeToUtf8Bytes(new { id = ++id, method = "Runtime.evaluate", @params = new { expression = "JSON.stringify(window.cameraResult || null)", returnByValue = true } });
                await socket.SendAsync(command, WebSocketMessageType.Text, true, token);
                using var reply = await ReplyAsync(socket, id, token);
                var value = reply.RootElement.GetProperty("result").GetProperty("result").GetProperty("value").GetString();
                if (value is not null && value != "null")
                {
                    using var result = JsonDocument.Parse(value);
                    if (!result.RootElement.GetProperty("passed").GetBoolean()) throw new InvalidOperationException("Browser consumer failed: " + value);
                    return result.RootElement.Clone();
                }
                await Task.Delay(200, token);
            }
        }
        finally
        {
            // Only this test's isolated browser process tree is terminated; no existing browser/profile is touched.
            try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { }
            await process.WaitForExitAsync(CancellationToken.None);
        }
    }
    private static async Task<JsonDocument> ReplyAsync(ClientWebSocket socket, int id, CancellationToken token)
    {
        var buffer = new byte[8192];
        while (true)
        {
            using var message = new MemoryStream(); WebSocketReceiveResult received;
            do
            {
                received = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), token);
                if (received.MessageType == WebSocketMessageType.Close) throw new IOException("Browser debugging connection closed.");
                message.Write(buffer, 0, received.Count);
                if (message.Length > 1_048_576) throw new IOException("Unexpectedly large browser reply.");
            } while (!received.EndOfMessage);
            var document = JsonDocument.Parse(message.ToArray());
            if (document.RootElement.TryGetProperty("id", out var resultId) && resultId.GetInt32() == id) return document;
            document.Dispose();
        }
    }
}
