using System.Buffers;
using System.Security.Cryptography;
using Moneta.Core;

namespace Moneta.Infrastructure.Storage;

public enum LockReason { Manual, Inactivity, SessionLocked, Suspending, Resuming, Closing }
public enum Disclosure { Csv, Excel, Qif, Ofx, Pdf, Printing, Preview, Clipboard, BankDetails, Report, Attachment, PlainCopy }

public sealed partial class MonetaFile
{
    public string? DisclosureWarning(Disclosure destination)
    {
        if (!Enum.IsDefined(destination)) throw new ArgumentOutOfRangeException(nameof(destination));
        return IsProtected ? L.Get("Security.Export") : null;
    }

    internal string Revision => fingerprint ?? throw ProtectedEnvelope.Failure();

    internal byte[] ProtectDraft(ReadOnlySpan<byte> draft)
    {
        if (draft.Length is 0 or > 64 * 1024 * 1024) throw ProtectedEnvelope.TooLarge();
        var result = new byte[60 + draft.Length];
        RandomNumberGenerator.Fill(result.AsSpan(0, 44));
        using var cipher = Key.Cipher(result.AsSpan(0, 32), "Moneta/draft/v1"u8);
        cipher.Encrypt(result.AsSpan(32, 12), draft, result.AsSpan(60), result.AsSpan(44, 16), Snapshot.Id.ToByteArray());
        return result;
    }

    internal void ReadDraft(byte[] draft, ReadOnlySpanAction<byte, object?> consume)
    {
        var data = new byte[draft.Length - 60];
        using var cipher = Key.Cipher(draft.AsSpan(0, 32), "Moneta/draft/v1"u8);
        try
        {
            cipher.Decrypt(draft.AsSpan(32, 12), draft.AsSpan(60), draft.AsSpan(44, 16), data, Snapshot.Id.ToByteArray());
            consume(data, null);
        }
        finally { CryptographicOperations.ZeroMemory(data); }
    }
}

/// <summary>
/// Owns the file. Keep all work synchronous inside Use/UseCommit and never retain the handle.
/// Lock ordering invariant: always acquire ProtectedSession.sync BEFORE DocumentWorkspace._stateSync.
/// Never invoke WPF Dispatcher or external callbacks while holding sync.
/// The owner seals pending edits before exposing them and clears all UI references on invalidation.
/// </summary>
public sealed class ProtectedSession : IDisposable
{
    private readonly object sync = new();
    private readonly Action<LockReason> invalidate;
    private readonly Action<LockReason>? beforeInactivityLock;
    private readonly string path;
    private readonly TimeProvider clock;
    private long timeoutTicks;
    private readonly ITimer timer;
    private long activity;
    private long commitEpoch;
    private long sessionOpenGeneration = 1;
    private string revision;
    private MonetaFile? file;
    private byte[]? draft;
    private CancellationTokenSource work = new();
    private bool disposed;
    private bool closingSession;
    private int locking;
    private bool busy;
    private bool invalidationFailed;
    private bool allowInactivityDraftStage;

    public ProtectedSession(MonetaFile opened, TimeSpan timeout, Action<LockReason> invalidate, TimeProvider? clock = null, Action<LockReason>? beforeInactivityLock = null)
    {
        ArgumentNullException.ThrowIfNull(invalidate);
        if (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromDays(1)) throw new ArgumentOutOfRangeException(nameof(timeout));
        opened.ValidateDraftHistoryReference();
        revision = opened.Revision;
        path = opened.FilePath;
        Volatile.Write(ref timeoutTicks, timeout.Ticks);
        this.invalidate = invalidate;
        this.beforeInactivityLock = beforeInactivityLock;
        this.clock = clock ?? TimeProvider.System;
        Interlocked.Exchange(ref activity, this.clock.GetTimestamp());
        Volatile.Write(ref file, opened);
        timer = this.clock.CreateTimer(_ => CheckInactivity(), null, timeout, Timeout.InfiniteTimeSpan);
    }

    private TimeSpan CurrentTimeout => TimeSpan.FromTicks(Volatile.Read(ref timeoutTicks));

    // Lock-free state queries preserve strict lock hierarchy (ProtectedSession.sync -> DocumentWorkspace._stateSync)
    // so callers holding _stateSync never acquire sync.
    public bool Locked =>
        Volatile.Read(ref file) is null ||
        Volatile.Read(ref locking) != 0 ||
        clock.GetElapsedTime(Interlocked.Read(ref activity)) >= CurrentTimeout;
    public bool IsLockRequested => Volatile.Read(ref locking) != 0;
    public long CommitEpoch => Volatile.Read(ref commitEpoch);
    public bool HasDraft => Volatile.Read(ref draft) is not null;
    public bool InvalidationFailed { get => Volatile.Read(ref invalidationFailed); private set => Volatile.Write(ref invalidationFailed, value); }
    public void ConfirmUiCleared() { lock (sync) InvalidationFailed = false; }

    private MonetaFile RequireOpen()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed), this);
        var current = Volatile.Read(ref file);
        if (closingSession || current is null || Volatile.Read(ref locking) != 0 || clock.GetElapsedTime(Interlocked.Read(ref activity)) >= CurrentTimeout)
            throw new DocumentException(DocumentError.Locked, L.Get("Security.Authentication"));
        return current;
    }

    public void UpdateTimeout(TimeSpan newTimeout)
    {
        if (newTimeout <= TimeSpan.Zero || newTimeout > TimeSpan.FromDays(1))
            throw new ArgumentOutOfRangeException(nameof(newTimeout));
        lock (sync)
        {
            if (Volatile.Read(ref disposed) || closingSession || Volatile.Read(ref file) is null)
                return;
            Volatile.Write(ref timeoutTicks, newTimeout.Ticks);
            var remaining = newTimeout - clock.GetElapsedTime(Interlocked.Read(ref activity));
            if (remaining <= TimeSpan.Zero) remaining = TimeSpan.FromMilliseconds(50);
            timer.Change(remaining, Timeout.InfiniteTimeSpan);
        }
    }

    public void Activity()
    {
        lock (sync)
        {
            RequireOpen();
            Interlocked.Exchange(ref activity, clock.GetTimestamp());
            timer.Change(CurrentTimeout, Timeout.InfiniteTimeSpan);
        }
    }

    public void Use(Action<MonetaFile, CancellationToken> operation)
    {
        lock (sync)
        {
            var opened = RequireOpen();
            if (busy) throw new InvalidOperationException();
            busy = true;
            try { operation(opened, work.Token); }
            finally { busy = false; }
        }
    }

    /// <summary>
    /// Runs a disk-committing operation synchronously under the session monitor.
    /// Calling <paramref name="markCommitted"/> (only after durable disk commit) clears any obsolete
    /// sealed draft and advances <see cref="CommitEpoch"/> even if a concurrent lock request arrived
    /// while the write was in progress. Returns true if a lock request was observed.
    /// </summary>
    public bool UseCommit(Action<MonetaFile, Action, CancellationToken> operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        lock (sync)
        {
            var opened = RequireOpen();
            if (busy) throw new InvalidOperationException();
            busy = true;
            var marked = false;
            void MarkCommitted()
            {
                if (marked) return;
                marked = true;
                ClearDraft();
                Interlocked.Increment(ref commitEpoch);
            }
            try
            {
                operation(opened, MarkCommitted, work.Token);
                return Volatile.Read(ref locking) != 0;
            }
            finally { busy = false; }
        }
    }

    public void StageDraft(ReadOnlySpan<byte> serialized) =>
        _ = StageDraftCore(serialized, expectedCommitEpoch: null);

    /// <summary>
    /// Seals a draft only if <see cref="CommitEpoch"/> still equals <paramref name="expectedCommitEpoch"/>.
    /// Returns false without throwing if a save committed after the draft was captured.
    /// On encryption or size failure, any previously sealed draft remains intact.
    /// </summary>
    public bool StageDraftIfCurrent(ReadOnlySpan<byte> serialized, long expectedCommitEpoch) =>
        StageDraftCore(serialized, expectedCommitEpoch);

    private bool StageDraftCore(ReadOnlySpan<byte> serialized, long? expectedCommitEpoch)
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed), this);
            if (expectedCommitEpoch.HasValue && Volatile.Read(ref commitEpoch) != expectedCommitEpoch.Value)
                return false;
            var current = Volatile.Read(ref file);
            if (closingSession || current is null || Volatile.Read(ref locking) != 0 ||
                (!Volatile.Read(ref allowInactivityDraftStage) && clock.GetElapsedTime(Interlocked.Read(ref activity)) >= CurrentTimeout))
                throw new DocumentException(DocumentError.Locked, L.Get("Security.Authentication"));
            var pending = current.ProtectDraft(serialized);
            var previous = Interlocked.Exchange(ref draft, pending);
            if (previous is not null) CryptographicOperations.ZeroMemory(previous);
            return true;
        }
    }

    public void ReadDraft(ReadOnlySpanAction<byte, object?> consume)
    {
        lock (sync) RequireOpen().ReadDraft(Volatile.Read(ref draft) ?? throw new InvalidOperationException(), consume);
    }

    public void ConfirmSavedOrDiscarded()
    {
        lock (sync) { RequireOpen(); ClearDraft(); }
    }

    private void ClearDraft()
    {
        var previous = Interlocked.Exchange(ref draft, null);
        if (previous is not null) CryptographicOperations.ZeroMemory(previous);
    }

    public void CheckInactivity()
    {
        long observedGeneration;
        lock (sync)
        {
            if (Volatile.Read(ref disposed) || closingSession || Volatile.Read(ref file) is null || Volatile.Read(ref locking) != 0)
                return;
            var remaining = CurrentTimeout - clock.GetElapsedTime(Interlocked.Read(ref activity));
            if (remaining > TimeSpan.Zero)
            {
                timer.Change(remaining, Timeout.InfiniteTimeSpan);
                return;
            }
            observedGeneration = Volatile.Read(ref sessionOpenGeneration);
        }

        if (beforeInactivityLock is not null && !Volatile.Read(ref disposed) && Volatile.Read(ref locking) == 0)
        {
            Volatile.Write(ref allowInactivityDraftStage, true);
            try { beforeInactivityLock(LockReason.Inactivity); }
            catch (Exception) { }
            finally { Volatile.Write(ref allowInactivityDraftStage, false); }
        }

        LockCore(LockReason.Inactivity, requireInactiveGeneration: observedGeneration);
    }

    public void Lock(LockReason reason = LockReason.Manual) => LockCore(reason, requireInactiveGeneration: null);

    private void LockCore(LockReason reason, long? requireInactiveGeneration)
    {
        if (Monitor.IsEntered(sync) && busy) throw new InvalidOperationException();
        if (requireInactiveGeneration is { } preGen &&
            (Volatile.Read(ref sessionOpenGeneration) != preGen ||
             clock.GetElapsedTime(Interlocked.Read(ref activity)) < CurrentTimeout))
            return;

        Interlocked.Increment(ref locking);
        var lockedNow = false;
        try
        {
            if (requireInactiveGeneration is { } midGen &&
                (Volatile.Read(ref sessionOpenGeneration) != midGen ||
                 clock.GetElapsedTime(Interlocked.Read(ref activity)) < CurrentTimeout))
                return;

            try { work.Cancel(); }
            catch (ObjectDisposedException) { }
            catch (AggregateException) { InvalidationFailed = true; }

            lock (sync)
            {
                var current = Volatile.Read(ref file);
                if (current is null) return;
                if (requireInactiveGeneration is { } syncGen)
                {
                    var remaining = CurrentTimeout - clock.GetElapsedTime(Interlocked.Read(ref activity));
                    if (Volatile.Read(ref sessionOpenGeneration) != syncGen || remaining > TimeSpan.Zero)
                    {
                        if (!Volatile.Read(ref disposed))
                        {
                            work.Dispose();
                            work = new();
                            if (remaining > TimeSpan.Zero)
                                timer.Change(remaining, Timeout.InfiniteTimeSpan);
                        }
                        return;
                    }
                }
                timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                Volatile.Write(ref file, null);
                revision = current.Revision;
                lockedNow = true;
                try { current.Dispose(); }
                catch (Exception) { InvalidationFailed = true; }
            }
            // The host may need to marshal to the dispatcher. Do not hold the operation monitor.
            if (lockedNow)
            {
                try { invalidate(reason); }
                catch (Exception) { InvalidationFailed = true; }
            }
        }
        finally { Interlocked.Decrement(ref locking); }
    }

    public void Unlock(ReadOnlySpan<char> password)
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed), this);
            if (closingSession || Volatile.Read(ref file) is not null || Volatile.Read(ref locking) != 0 || InvalidationFailed)
                throw new InvalidOperationException();
            var candidate = MonetaFile.OpenProtected(path, password);
            if (candidate.Revision != revision || Volatile.Read(ref locking) != 0) { candidate.Close(); throw ProtectedEnvelope.Failure(); }
            work.Dispose();
            work = new();
            // Publish fresh activity timestamp & generation BEFORE exposing `file` to lock-free readers.
            Interlocked.Exchange(ref activity, clock.GetTimestamp());
            Interlocked.Increment(ref sessionOpenGeneration);
            Volatile.Write(ref file, candidate);
            timer.Change(CurrentTimeout, Timeout.InfiniteTimeSpan);
        }
    }

    public void Dispose()
    {
        lock (sync)
        {
            if (Volatile.Read(ref disposed)) return;
            if (busy) throw new InvalidOperationException();
            closingSession = true;
        }
        Lock(LockReason.Closing);
        lock (sync)
        {
            if (Volatile.Read(ref draft) is not null)
            {
                closingSession = false;
                throw new InvalidOperationException(L.Get("Security.Recovery"));
            }
            Volatile.Write(ref disposed, true);
            timer.Dispose();
            work.Dispose();
        }
    }
}
