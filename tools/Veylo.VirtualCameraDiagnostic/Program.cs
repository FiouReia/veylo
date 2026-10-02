using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Veylo.Core;
using Veylo.Platform.Windows;

var seconds = args.Length > 0 && int.TryParse(args[0], out var parsed) ? Math.Clamp(parsed, 1, 300) : 30;
var verify = args.Contains("--verify");
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(verify ? 60 : seconds + 10));
Task<object>? checks = null;
await using var output = new VideoOutput();
await output.StartAsync(() => new ObsVirtualCameraSink());
using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1d / 30));
var start = Stopwatch.GetTimestamp(); var count = 0;
while ((verify ? checks is null || !checks.IsCompleted : Stopwatch.GetElapsedTime(start).TotalSeconds < seconds)
       && await timer.WaitForNextTickAsync(timeout.Token))
{
    using var frame = new VideoFrame(640, 360, Stopwatch.GetTimestamp());
    // Synthetic red/blue alternation proves consumer-visible changes without accessing a physical camera.
    MemoryMarshal.Cast<byte, uint>(frame.Buffer.AsSpan(0, frame.Length)).Fill((count / 15) % 2 == 0 ? 0xffff0000u : 0xff0000ffu);
    output.Publish(frame);
    if (++count == 5) Console.WriteLine("READY: synthetic red/blue pattern on Veylo Camera");
    if (verify && count == 10) checks = ConsumerChecks.RunAsync(timeout.Token);
    if (output.Failure is { } failure) throw new InvalidOperationException("Output diagnostic failed.", failure);
}
Console.WriteLine(JsonSerializer.Serialize(output.Metrics));
if (checks is not null) Console.WriteLine(JsonSerializer.Serialize(await checks));
await output.StopAsync();
