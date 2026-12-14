using System.Text.RegularExpressions;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// STRWIN-0379: source-level invariants for broadcast startup, shutdown, capture failure containment,
/// and async cast menu anchoring (S04-1, S04-2, S05-20, S06-5).
/// </summary>
public sealed class BroadcastSessionLifecycleSourceTests
{
    private static AppSourceFile Source(string fileName) => Assert.Single(AppSourceFile.LoadAll(fileName));

    private static string Body(AppSourceFile file, string declarationPattern)
    {
        var match = Regex.Match(file.Masked, declarationPattern);
        Assert.True(match.Success, $"{file.Name}: no declaration matches {declarationPattern}");
        var open = file.Masked.IndexOf('{', match.Index);
        var arrow = file.Masked.IndexOf("=>", match.Index, StringComparison.Ordinal);
        if (arrow >= 0 && (open < 0 || arrow < open))
        {
            return file.Masked[arrow..file.Masked.IndexOf(';', arrow)];
        }

        var depth = 0;
        for (var position = open; position < file.Masked.Length; position++)
        {
            depth += file.Masked[position] switch { '{' => 1, '}' => -1, _ => 0 };
            if (depth == 0)
            {
                return file.Masked[open..(position + 1)];
            }
        }

        throw new InvalidOperationException($"{file.Name}: unbalanced braces after {declarationPattern}");
    }

    [Fact]
    public void S06_5_CastGuardsLoadedWindowAndAnchorPresentationSourceAfterAwait()
    {
        var window = Source("BroadcastWindow.xaml.cs");
        var cast = Body(window, @"private void Cast\(");
        var buildAt = cast.IndexOf("BuildCastMenuAsync(", StringComparison.Ordinal);
        var loadedAt = cast.IndexOf("!IsLoaded", StringComparison.Ordinal);
        var openAt = cast.IndexOf("Open(", StringComparison.Ordinal);
        Assert.True(buildAt >= 0 && loadedAt > buildAt && openAt > loadedAt,
            "Cast must check !IsLoaded after awaiting BuildCastMenuAsync and before Open");

        var open = Body(window, @"private static void Open\(");
        Assert.Contains("!anchor.IsLoaded", open, StringComparison.Ordinal);
        Assert.Contains("PresentationSource.FromVisual(anchor)", open, StringComparison.Ordinal);
    }

    [Fact]
    public void S04_VideoWorkerAndProbeContainAllExceptions()
    {
        var video = Source("WindowsVideoBroadcast.cs");
        var run = Body(video, @"private void Run\(");
        Assert.Contains("catch (Exception exception)", run, StringComparison.Ordinal);
        Assert.DoesNotContain("when (IsCaptureFailure(exception))", run, StringComparison.Ordinal);

        var probe = Body(video, @"internal static Task<bool> EncoderAvailableAsync\(Func<IDisposable>");
        Assert.Contains("catch (Exception)", probe, StringComparison.Ordinal);

        var startVideo = Body(Source("BroadcastProducerService.Video.cs"), @"private async Task<bool> StartVideoAsync\(");
        var waitAt = startVideo.IndexOf("video.StartAsync().WaitAsync(cancel)", StringComparison.Ordinal);
        Assert.True(waitAt >= 0);
        var afterWait = startVideo[waitAt..];
        Assert.Contains("catch (Exception exception)", afterWait, StringComparison.Ordinal);
        Assert.DoesNotContain("WindowsVideoBroadcast.IsCaptureFailure(exception)", afterWait, StringComparison.Ordinal);
    }

    [Fact]
    public void S05_20_StartAndTeardownIsolateCleanupAndDisposal()
    {
        var producer = Source("BroadcastProducerService.cs");
        var startCore = Body(producer, @"private async Task<bool> StartCoreAsync\(");
        Assert.Contains("if (!registered)", startCore, StringComparison.Ordinal);

        var startVideo = Body(Source("BroadcastProducerService.Video.cs"), @"private async Task<bool> StartVideoAsync\(");
        Assert.Contains("if (!registered)", startVideo, StringComparison.Ordinal);

        var teardown = Body(producer, @"private async Task TeardownAsync\(");
        Assert.Contains("RunTeardownStepAsync(", teardown, StringComparison.Ordinal);
        Assert.Contains("RunTeardownStep(", teardown, StringComparison.Ordinal);
    }
}
