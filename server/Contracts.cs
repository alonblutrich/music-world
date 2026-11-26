namespace MusicWorld;
public sealed record DeviceInfo(string Id, string Name, string MixScope, int SampleRate = 0, int Channels = 0);
public sealed record Metrics(string SessionId, long Generation, long Seq, DateTimeOffset Utc, string State, string Signal,
    double Rms, double Low, double Mid, double High, double Peak, double[] Spectrum, DeviceInfo? Device, string? Error);
public sealed record SessionInfo(string Token, string SessionId, long Generation, string State, DeviceInfo? Device, string? Error, int LeaseMs);
public sealed record StartRequest(long Generation, string RequestId);
public sealed record StopRequest(long Generation);
public sealed record Analysis(double Rms, double Low, double Mid, double High, double Peak, double[] Spectrum);
public interface ILoopback : IDisposable { DeviceInfo Device { get; } Analysis? Poll(); bool IsDefaultDevice(); }
public interface ILoopbackFactory { DeviceInfo Probe(); ILoopback Start(); }
public sealed class ApiException(int status, string message) : Exception(message) { public int Status { get; } = status; }