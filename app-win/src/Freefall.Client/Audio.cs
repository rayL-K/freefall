using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Freefall.Client.Win32;

namespace Freefall.Client;

public static class AudioLevel
{
    public static double Rms(ReadOnlySpan<short> samples)
    {
        if (samples.IsEmpty) return 0;
        double sum = 0;
        foreach (var v in samples)
        {
            var f = v / 32768.0;
            sum += f * f;
        }
        return Math.Sqrt(sum / samples.Length);
    }

    public static double Level(ReadOnlySpan<short> samples)
    {
        var r = Rms(samples);
        if (r <= 0) return 0;
        var db = 20.0 * Math.Log10(r);
        return Math.Clamp((db + 50.0) / 50.0, 0.0, 1.0);
    }

    public static double LevelFromPcm16Le(ReadOnlySpan<byte> pcm)
    {
        var count = pcm.Length / 2;
        if (count == 0) return 0;
        double sum = 0;
        for (var i = 0; i < count; i++)
        {
            var s = BinaryPrimitives.ReadInt16LittleEndian(pcm.Slice(i * 2, 2));
            var f = s / 32768.0;
            sum += f * f;
        }
        var r = Math.Sqrt(sum / count);
        if (r <= 0) return 0;
        var db = 20.0 * Math.Log10(r);
        return Math.Clamp((db + 50.0) / 50.0, 0.0, 1.0);
    }
}

/// <summary>
/// Captures 24 kHz mono 16-bit PCM audio in 40 ms (1920-byte) chunks via winmm waveIn.
/// Microphone opens only while running.
/// </summary>
public sealed class MicStreamer : IDisposable
{
    private const int SampleRate = 24_000;
    private const int ChunkMs = 40;
    private const int BufferBytes = SampleRate * ChunkMs / 1000 * 2; // 1920 bytes
    private const int BufferCount = 4;

    private readonly object _gate = new();
    private nint _hWaveIn;
    private NativeMethods.WaveProc? _callback;
    private readonly List<BufferSlot> _slots = [];
    private volatile bool _running;
    private volatile bool _stopping;

    public event Action<byte[]>? OnChunk;
    public event Action<double>? OnLevel;

    public bool Running => _running;
    public static bool HasMicrophone => NativeMethods.waveInGetNumDevs() > 0;

    private sealed class BufferSlot
    {
        public byte[] Data = new byte[BufferBytes];
        public GCHandle DataHandle;
        public GCHandle HeaderHandle;
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_running) return;
            if (!HasMicrophone)
            {
                throw new InvalidOperationException("No microphone input device found.");
            }
            _stopping = false;
            var fmt = new NativeMethods.WAVEFORMATEX
            {
                wFormatTag = NativeMethods.WAVE_FORMAT_PCM,
                nChannels = 1,
                nSamplesPerSec = SampleRate,
                wBitsPerSample = 16,
                nBlockAlign = 2,
                nAvgBytesPerSec = SampleRate * 2,
                cbSize = 0,
            };
            _callback = WaveInCallback;
            var rc = NativeMethods.waveInOpen(out _hWaveIn, 0xFFFF_FFFF, ref fmt, _callback, 0, NativeMethods.CALLBACK_FUNCTION);
            if (rc != 0 || _hWaveIn == 0)
            {
                throw new InvalidOperationException($"Microphone unavailable (waveInOpen error {rc}).");
            }

            _slots.Clear();
            var hdrSize = Marshal.SizeOf<NativeMethods.WAVEHDR>();
            for (var i = 0; i < BufferCount; i++)
            {
                var slot = new BufferSlot();
                slot.DataHandle = GCHandle.Alloc(slot.Data, GCHandleType.Pinned);
                var hdr = new NativeMethods.WAVEHDR
                {
                    lpData = slot.DataHandle.AddrOfPinnedObject(),
                    dwBufferLength = (uint)slot.Data.Length,
                };
                slot.HeaderHandle = GCHandle.Alloc(hdr, GCHandleType.Pinned);
                var pHdr = slot.HeaderHandle.AddrOfPinnedObject();
                NativeMethods.waveInPrepareHeader(_hWaveIn, pHdr, hdrSize);
                NativeMethods.waveInAddBuffer(_hWaveIn, pHdr, hdrSize);
                _slots.Add(slot);
            }

            rc = NativeMethods.waveInStart(_hWaveIn);
            if (rc != 0)
            {
                CleanupLocked();
                throw new InvalidOperationException($"Microphone start failed (error {rc}).");
            }
            _running = true;
        }
    }

    private void WaveInCallback(nint hwi, uint uMsg, nint dwInstance, nint dwParam1, nint dwParam2)
    {
        if (uMsg != NativeMethods.WIM_DATA || _stopping || !_running || dwParam1 == 0)
        {
            return;
        }
        var hdr = Marshal.PtrToStructure<NativeMethods.WAVEHDR>(dwParam1);
        var recorded = (int)hdr.dwBytesRecorded;
        if (recorded > 0 && hdr.lpData != 0)
        {
            var chunk = new byte[recorded];
            Marshal.Copy(hdr.lpData, chunk, 0, recorded);
            OnLevel?.Invoke(AudioLevel.LevelFromPcm16Le(chunk));
            OnChunk?.Invoke(chunk);
        }
        if (!_stopping && _running && _hWaveIn != 0)
        {
            try
            {
                NativeMethods.waveInAddBuffer(_hWaveIn, dwParam1, Marshal.SizeOf<NativeMethods.WAVEHDR>());
            }
            catch
            {
                // Ignore if stopping concurrently
            }
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (!_running && _hWaveIn == 0) return;
            _stopping = true;
            _running = false;
            CleanupLocked();
        }
    }

    private void CleanupLocked()
    {
        if (_hWaveIn != 0)
        {
            try { NativeMethods.waveInStop(_hWaveIn); } catch { }
            try { NativeMethods.waveInReset(_hWaveIn); } catch { }
            var hdrSize = Marshal.SizeOf<NativeMethods.WAVEHDR>();
            foreach (var slot in _slots)
            {
                if (slot.HeaderHandle.IsAllocated)
                {
                    try { NativeMethods.waveInUnprepareHeader(_hWaveIn, slot.HeaderHandle.AddrOfPinnedObject(), hdrSize); } catch { }
                    slot.HeaderHandle.Free();
                }
                if (slot.DataHandle.IsAllocated)
                {
                    slot.DataHandle.Free();
                }
            }
            _slots.Clear();
            try { NativeMethods.waveInClose(_hWaveIn); } catch { }
            _hWaveIn = 0;
        }
        _callback = null;
    }

    public void Dispose() => Stop();
}

/// <summary>
/// Streams 24 kHz mono PCM16 agent voice chunks to the default audio output via winmm waveOut.
/// </summary>
public sealed class VoicePlayer : IDisposable
{
    private const int SampleRate = 24_000;
    private readonly object _gate = new();
    private nint _hWaveOut;
    private NativeMethods.WaveProc? _callback;
    private readonly ConcurrentDictionary<nint, OutBuffer> _inFlight = new();
    private bool _started;

    public event Action<double>? OnLevel;

    private sealed class OutBuffer
    {
        public byte[] Data = [];
        public GCHandle DataHandle;
        public GCHandle HeaderHandle;
    }

    public void Play(byte[] pcm)
    {
        if (pcm.Length < 2) return;
        OnLevel?.Invoke(AudioLevel.LevelFromPcm16Le(pcm));
        lock (_gate)
        {
            if (!_started)
            {
                var fmt = new NativeMethods.WAVEFORMATEX
                {
                    wFormatTag = NativeMethods.WAVE_FORMAT_PCM,
                    nChannels = 1,
                    nSamplesPerSec = SampleRate,
                    wBitsPerSample = 16,
                    nBlockAlign = 2,
                    nAvgBytesPerSec = SampleRate * 2,
                    cbSize = 0,
                };
                _callback = WaveOutCallback;
                var rc = NativeMethods.waveOutOpen(out _hWaveOut, 0xFFFF_FFFF, ref fmt, _callback, 0, NativeMethods.CALLBACK_FUNCTION);
                if (rc != 0 || _hWaveOut == 0)
                {
                    return;
                }
                _started = true;
            }

            var buf = new OutBuffer { Data = pcm };
            buf.DataHandle = GCHandle.Alloc(buf.Data, GCHandleType.Pinned);
            var hdr = new NativeMethods.WAVEHDR
            {
                lpData = buf.DataHandle.AddrOfPinnedObject(),
                dwBufferLength = (uint)buf.Data.Length,
            };
            buf.HeaderHandle = GCHandle.Alloc(hdr, GCHandleType.Pinned);
            var pHdr = buf.HeaderHandle.AddrOfPinnedObject();
            var hdrSize = Marshal.SizeOf<NativeMethods.WAVEHDR>();
            if (NativeMethods.waveOutPrepareHeader(_hWaveOut, pHdr, hdrSize) != 0)
            {
                FreeOutBuffer(buf);
                return;
            }
            _inFlight[pHdr] = buf;
            if (NativeMethods.waveOutWrite(_hWaveOut, pHdr, hdrSize) != 0)
            {
                _inFlight.TryRemove(pHdr, out _);
                try { NativeMethods.waveOutUnprepareHeader(_hWaveOut, pHdr, hdrSize); } catch { }
                FreeOutBuffer(buf);
            }
        }
    }

    private void WaveOutCallback(nint hwo, uint uMsg, nint dwInstance, nint dwParam1, nint dwParam2)
    {
        if (uMsg != NativeMethods.WOM_DONE || dwParam1 == 0) return;
        if (_inFlight.TryRemove(dwParam1, out var buf))
        {
            try
            {
                if (_hWaveOut != 0)
                {
                    NativeMethods.waveOutUnprepareHeader(_hWaveOut, dwParam1, Marshal.SizeOf<NativeMethods.WAVEHDR>());
                }
            }
            catch { }
            FreeOutBuffer(buf);
        }
    }

    private static void FreeOutBuffer(OutBuffer buf)
    {
        if (buf.HeaderHandle.IsAllocated) buf.HeaderHandle.Free();
        if (buf.DataHandle.IsAllocated) buf.DataHandle.Free();
    }

    public void Flush()
    {
        lock (_gate)
        {
            if (!_started || _hWaveOut == 0) return;
            try { NativeMethods.waveOutReset(_hWaveOut); } catch { }
            DrainInFlightLocked();
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (!_started && _hWaveOut == 0) return;
            _started = false;
            if (_hWaveOut != 0)
            {
                try { NativeMethods.waveOutReset(_hWaveOut); } catch { }
                DrainInFlightLocked();
                try { NativeMethods.waveOutClose(_hWaveOut); } catch { }
                _hWaveOut = 0;
            }
            _callback = null;
        }
    }

    private void DrainInFlightLocked()
    {
        var hdrSize = Marshal.SizeOf<NativeMethods.WAVEHDR>();
        foreach (var kv in _inFlight.ToArray())
        {
            if (_inFlight.TryRemove(kv.Key, out var buf))
            {
                try
                {
                    if (_hWaveOut != 0)
                    {
                        NativeMethods.waveOutUnprepareHeader(_hWaveOut, kv.Key, hdrSize);
                    }
                }
                catch { }
                FreeOutBuffer(buf);
            }
        }
    }

    public void Dispose() => Stop();
}
