using Microsoft.ML.OnnxRuntime;

namespace Veylo.AI;

public enum InferenceBackend { Cpu, DirectML, Automatic }

public sealed record InferenceSettings(InferenceBackend Backend = InferenceBackend.Cpu, int AdapterIndex = 0,
    string? ProfilePrefix = null, Action<Exception>? FallbackReporter = null)
{
    public InferenceSession CreateSession(byte[] model, out string provider)
    {
        if (Backend != InferenceBackend.Cpu)
        {
            try
            {
                using var options = Options(directML: true);
                options.AppendExecutionProvider_DML(AdapterIndex);
                var session = new InferenceSession(model, options);
                provider = $"DirectML adapter {AdapterIndex} (CPU nodes allowed)";
                return session;
            }
            catch (Exception error) when (Backend == InferenceBackend.Automatic &&
                error is OnnxRuntimeException or DllNotFoundException or EntryPointNotFoundException)
            {
                using var options = Options(directML: false);
                var session = new InferenceSession(model, options);
                FallbackReporter?.Invoke(error);
                provider = "CPU fallback (DirectML initialization unavailable)";
                return session;
            }
        }
        using (var options = Options(directML: false))
        {
            var session = new InferenceSession(model, options);
            provider = "CPU";
            return session;
        }
    }

    private SessionOptions Options(bool directML)
    {
        var options = new SessionOptions
        {
            IntraOpNumThreads = 2, InterOpNumThreads = 1,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
            EnableMemoryPattern = !directML
        };
        if (ProfilePrefix is not null)
        {
            options.ProfileOutputPathPrefix = ProfilePrefix;
            options.EnableProfiling = true;
        }
        return options;
    }
}
