using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using KeyTrace.Core;
using Microsoft.Win32.SafeHandles;

namespace KeyTrace.Win;

internal enum Operation { Hello, Commands, Refresh, Stamp, Gate, Save, Flush, Delete, Restored, Hidden, Release, Quit }
internal enum View { Open, Settings, Panel, Toggle, Quit, Launch }
internal record ViewAction(View Kind, int X = 0, int Y = 0);
internal record Selection(int Page, Period Period, Interval Range, int Year, string Device);
internal record Request(Operation Kind, long Epoch, long Revision, string Device, bool Checking, bool Demo,
    Preferences? Options = null, Interval? Range = null, Selection? LastView = null);
internal sealed class Snapshot
{
    public string? Error { get; init; }
    public Preferences? Options { get; init; }
    public string[]? Warnings { get; init; }
    public ViewAction[]? Actions { get; init; }
    public Selection? LastView { get; init; }
    public bool Released { get; init; }
    public bool Enabled { get; init; }
    public bool Running { get; init; }
    public bool Suspended { get; init; }
    public int DevicesChanged { get; init; }
    public int Speed { get; init; }
    public int AllSpeed { get; init; }
    public long Epoch { get; init; }
    public long Revision { get; init; }
    public Row[]? Pending { get; init; }
    public Hour[]? Created { get; init; }
    public Row[]? Overlapping { get; init; }
}

// One local connection per UI lifetime. Only preferences, commands and aggregate counters cross it.
internal static class Wire
{
    [DllImport("kernel32.dll")]
    internal static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int id);
    [DllImport("kernel32.dll")]
    internal static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int id);
    internal static string Name(Guid id) => "KeyTraceWin.UI." + id.ToString("N");
    internal static string Signal(Guid id) => @"Local\" + Name(id);

    internal static async Task<T> Read<T>(Stream pipe, int limit, CancellationToken token)
    {
        var header = new byte[4];
        await pipe.ReadExactlyAsync(header, token).ConfigureAwait(false);
        int size = BitConverter.ToInt32(header);
        if (size <= 0 || size > limit) throw new InvalidDataException("KeyTrace IPC");
        var bytes = new byte[size];
        await pipe.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
        return JsonSerializer.Deserialize<T>(bytes, Data.Json) ?? throw new InvalidDataException();
    }
    internal static async Task Write(Stream pipe, byte[] data, CancellationToken token)
    {
        await pipe.WriteAsync(BitConverter.GetBytes(data.Length), token).ConfigureAwait(false);
        await pipe.WriteAsync(data, token).ConfigureAwait(false);
    }
}

internal sealed class InterfaceLink : IDisposable
{
    private readonly Guid id = Guid.NewGuid();
    private readonly NamedPipeServerStream pipe;
    private readonly CancellationTokenSource stop = new();
    private readonly EventWaitHandle wake;
    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int pid);
    internal Process Child { get; }
    internal bool Closing { get; set; }
    internal void Signal()
    {
        if (!Entry.Probe) AllowSetForegroundWindow(Child.Id);
        wake.Set();
    }

    internal InterfaceLink()
    {
        pipe = new(Wire.Name(id), PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        wake = new(false, EventResetMode.AutoReset, Wire.Signal(id));
        try
        {
            Child = UpdateInstaller.Run(Environment.ProcessPath!, "--interface", id.ToString("N"));
            if (!Entry.Probe) AllowSetForegroundWindow(Child.Id);
        }
        catch { pipe.Dispose(); wake.Dispose(); stop.Dispose(); throw; }
    }
    internal async Task Serve(Resident host)
    {
        var token = stop.Token;
        string? error = null;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(25));
            await pipe.WaitForConnectionAsync(timeout.Token).ConfigureAwait(false);
            if (!Wire.GetNamedPipeClientProcessId(pipe.SafePipeHandle, out int pid) || pid != Child.Id)
                throw new InvalidDataException("KeyTrace UI");
            while (true)
            {
                var request = await Wire.Read<Request>(pipe, 2 << 20, token).ConfigureAwait(false);
                // Serialize while on the input thread, so no mutable totals can change mid-reply.
                var bytes = await host.InvokeAsync(() =>
                {
                    try { return JsonSerializer.SerializeToUtf8Bytes(host.Dispatch(request), Data.Json); }
                    catch (Exception e) { return JsonSerializer.SerializeToUtf8Bytes(new Snapshot { Error = e.Message }, Data.Json); }
                }, token).ConfigureAwait(false);
                await Wire.Write(pipe, bytes, token).ConfigureAwait(false);
                if (Closing) break;
            }
        }
        catch (Exception ex) { error = ex.Message; }
        if (token.IsCancellationRequested) return;
        pipe.Dispose();
        // Let both processes release the portable executable before an update replaces it.
        try { await Child.WaitForExitAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        if (!token.IsCancellationRequested && !host.IsDisposed)
            await host.InvokeAsync(() => host.Disconnected(this, error), token).ConfigureAwait(false);
    }
    public void Dispose()
    {
        stop.Cancel();
        pipe.Dispose();
        wake.Dispose();
        Child.Dispose();
        stop.Dispose();
    }
}

internal sealed class ResidentLink : IDisposable
{
    private readonly NamedPipeClientStream pipe;
    private readonly Workspace state;
    internal EventWaitHandle Wake { get; }
    internal int HostId { get; }
    internal bool Disconnected { get; private set; }
    internal long Epoch { get; private set; } = -1;
    internal long Revision { get; private set; } = -1;
    internal int Speed { get; private set; }
    internal int AllSpeed { get; private set; }
    internal bool Suspended { get; private set; }
    internal int DevicesChanged { get; private set; }
    internal ResidentLink(Guid id, Workspace state)
    {
        this.state = state;
        pipe = new(".", Wire.Name(id), PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        pipe.Connect(10000);
        if (!Wire.GetNamedPipeServerProcessId(pipe.SafePipeHandle, out int pid))
            throw new InvalidDataException("KeyTrace host");
        using var host = Process.GetProcessById(pid);
        if (!string.Equals(host.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("KeyTrace host");
        HostId = pid;
        Wake = EventWaitHandle.OpenExisting(Wire.Signal(id));
    }

    internal Snapshot Send(Operation kind, Preferences? options = null, bool checking = false, Interval? range = null,
        Selection? lastView = null)
    {
        var request = new Request(kind, Epoch, Revision, state.Device, checking, state.Demo, options, range, lastView);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        Snapshot reply;
        try
        {
            Wire.Write(pipe, JsonSerializer.SerializeToUtf8Bytes(request, Data.Json), timeout.Token).GetAwaiter().GetResult();
            reply = Wire.Read<Snapshot>(pipe, 64 << 20, timeout.Token).GetAwaiter().GetResult();
        }
        catch
        {
            Disconnected = true;
            pipe.Dispose();
            System.Windows.Application.Current?.Shutdown(1);
            throw;
        }
        if (reply.Error != null) throw new IOException(reply.Error);
        if (kind is Operation.Stamp or Operation.Hidden or Operation.Quit or Operation.Release) return reply;
        if (reply.Options != null) state.Counter.Options = reply.Options;
        if (reply.Warnings != null) state.Warnings.AddRange(reply.Warnings);
        if (reply.Epoch != Epoch)
        {
            state.Counter.Session.Load(reply.Created ?? [], reply.Overlapping ?? []);
            state.DropCache();
        }
        if (reply.Pending != null)
        {
            state.Counter.Pending.Clear();
            foreach (var row in reply.Pending) state.Counter.Pending.Add(row.Slot, row.Totals);
        }
        state.P.Enabled = reply.Enabled;
        if (reply.Running != state.Counter.Running) state.Counter.Gate(reply.Running);
        Epoch = reply.Epoch;
        Revision = reply.Revision;
        Speed = reply.Speed;
        AllSpeed = reply.AllSpeed;
        Suspended = reply.Suspended;
        DevicesChanged = reply.DevicesChanged;
        return reply;
    }
    public void Dispose()
    {
        Wake.Dispose();
        pipe.Dispose();
    }
}
