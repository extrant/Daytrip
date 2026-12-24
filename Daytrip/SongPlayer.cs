using System.Runtime.InteropServices;
using Dalamud.Plugin.Services;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Daytrip;

/// <summary>在自己的线程里循环播一个本机音频文件，边解码边加朦胧效果。解码用 Windows 自带的，系统能放的格式都行。</summary>
internal sealed unsafe class SongPlayer : IDisposable
{
    private const int Buffers = 4, BufferMilliseconds = 120, Channels = 2;
    private const uint FirstAudio = unchecked((uint)MF.MF_SOURCE_READER_FIRST_AUDIO_STREAM);

    private readonly string _path;
    private readonly float _level;
    private readonly IPluginLog _log;
    private readonly Thread _thread;
    private bool _stop;

    public SongPlayer(string path, float level, IPluginLog log)
    {
        (_path, _level, _log) = (path, level, log);
        _thread = new Thread(Run) { IsBackground = true, Name = "Daytrip music" };
        _thread.Start();
    }

    /// <summary>放不了时的原因。</summary>
    public string? Problem { get; private set; }

    public void Dispose()
    {
        Volatile.Write(ref _stop, true);
        _thread.Join();
    }

    private void Run()
    {
        try
        {
            Marshal.ThrowExceptionForHR(MFStartup((uint)MF.MF_VERSION, 0));
            try { Play(); }
            finally { MFShutdown(); }
        }
        catch (Exception ex)
        {
            Problem = "这个文件放不了，换成 mp3 试试。";
            _log.Warning(ex, "音乐放不了");
        }
    }

    private void Play()
    {
        using var output = new Output();
        Haze? haze = null;
        while (!_stop)
        {
            var reader = Open(out var rate, out var channels);
            var heard = false;
            try
            {
                haze ??= new Haze(rate);
                output.Open(rate);
                while (!_stop && Read(reader, channels, out var samples))
                {
                    if (samples.Length == 0) continue;
                    heard = true;
                    haze.Process(samples, _level);
                    output.Write(samples, ref _stop);
                }
            }
            finally { reader->Release(); }
            if (!heard && !_stop) throw new InvalidDataException("文件里没有声音");
        }
    }

    private IMFSourceReader* Open(out int rate, out int channels)
    {
        IMFSourceReader* reader = null;
        IMFMediaType* wanted = null, actual = null;
        try
        {
            fixed (char* path = _path) Marshal.ThrowExceptionForHR(MFCreateSourceReaderFromURL(path, null, &reader));
            Marshal.ThrowExceptionForHR(MFCreateMediaType(&wanted));
            Guid majorKey = MF.MF_MT_MAJOR_TYPE, subKey = MF.MF_MT_SUBTYPE, audio = MFMediaType_Audio, real = MFAudioFormat.MFAudioFormat_Float;
            Guid rateKey = MF.MF_MT_AUDIO_SAMPLES_PER_SECOND, channelKey = MF.MF_MT_AUDIO_NUM_CHANNELS;
            Marshal.ThrowExceptionForHR(wanted->SetGUID(&majorKey, &audio));
            Marshal.ThrowExceptionForHR(wanted->SetGUID(&subKey, &real));
            Marshal.ThrowExceptionForHR(reader->SetCurrentMediaType(FirstAudio, null, wanted));
            Marshal.ThrowExceptionForHR(reader->GetCurrentMediaType(FirstAudio, &actual));
            uint r, c;
            Marshal.ThrowExceptionForHR(actual->GetUINT32(&rateKey, &r));
            Marshal.ThrowExceptionForHR(actual->GetUINT32(&channelKey, &c));
            (rate, channels) = ((int)r, (int)c);
            return reader;
        }
        catch
        {
            if (reader != null) reader->Release();
            throw;
        }
        finally
        {
            if (wanted != null) wanted->Release();
            if (actual != null) actual->Release();
        }
    }

    // 返回假 = 放完了。不管原来几个声道，都整理成左右两个
    private static bool Read(IMFSourceReader* reader, int channels, out float[] samples)
    {
        samples = [];
        uint stream, flags;
        long time;
        IMFSample* sample = null;
        Marshal.ThrowExceptionForHR(reader->ReadSample(FirstAudio, 0, &stream, &flags, &time, &sample));
        if (sample == null) return (flags & (uint)MF_SOURCE_READER_FLAG.MF_SOURCE_READERF_ENDOFSTREAM) == 0;
        IMFMediaBuffer* buffer = null;
        try
        {
            Marshal.ThrowExceptionForHR(sample->ConvertToContiguousBuffer(&buffer));
            byte* bytes;
            uint length;
            Marshal.ThrowExceptionForHR(buffer->Lock(&bytes, null, &length));
            var source = new ReadOnlySpan<float>(bytes, (int)length / sizeof(float));
            samples = new float[source.Length / channels * Channels];
            for (int from = 0, to = 0; to < samples.Length; from += channels, to += Channels)
                (samples[to], samples[to + 1]) = (source[from], source[from + (channels > 1 ? 1 : 0)]);
            buffer->Unlock();
            return true;
        }
        finally
        {
            if (buffer != null) buffer->Release();
            sample->Release();
        }
    }

    /// <summary>系统默认的播放设备，几块缓冲轮着用。</summary>
    private sealed class Output : IDisposable
    {
        private HWAVEOUT _device;
        private WAVEHDR* _headers;
        private int _size, _next, _filled;

        public void Open(int rate)
        {
            if (_headers != null) return;
            var format = new WAVEFORMATEX
            {
                wFormatTag = 3,                 // 32 位浮点
                nChannels = Channels,
                nSamplesPerSec = (uint)rate,
                wBitsPerSample = 32,
                nBlockAlign = Channels * sizeof(float),
                nAvgBytesPerSec = (uint)(rate * Channels * sizeof(float)),
            };
            HWAVEOUT device;
            if (waveOutOpen(&device, WAVE.WAVE_MAPPER, &format, 0, 0, 0) is not 0 and var error) throw new InvalidOperationException($"打不开播放设备（{error}）");
            _device = device;
            _size = rate * BufferMilliseconds / 1000 * Channels;
            _headers = (WAVEHDR*)NativeMemory.AllocZeroed(Buffers, (nuint)sizeof(WAVEHDR));
            for (var i = 0; i < Buffers; i++)
            {
                _headers[i].lpData = (sbyte*)NativeMemory.AllocZeroed((nuint)_size, sizeof(float));
                _headers[i].dwBufferLength = (uint)(_size * sizeof(float));
                waveOutPrepareHeader(_device, &_headers[i], (uint)sizeof(WAVEHDR));
                _headers[i].dwFlags |= WHDR_DONE;
            }
        }

        public void Write(ReadOnlySpan<float> samples, ref bool stop)
        {
            while (samples.Length > 0)
            {
                var header = &_headers[_next];
                while ((Volatile.Read(ref header->dwFlags) & WHDR_DONE) == 0)
                {
                    if (Volatile.Read(ref stop)) return;
                    Thread.Sleep(10);
                }
                var count = Math.Min(samples.Length, _size - _filled);
                samples[..count].CopyTo(new Span<float>((float*)header->lpData + _filled, count));
                samples = samples[count..];
                _filled += count;
                if (_filled < _size) return;
                _filled = 0;
                header->dwFlags &= ~(uint)WHDR_DONE;
                waveOutWrite(_device, header, (uint)sizeof(WAVEHDR));
                _next = (_next + 1) % Buffers;
            }
        }

        public void Dispose()
        {
            if (_headers == null) return;
            waveOutReset(_device);
            for (var i = 0; i < Buffers; i++)
            {
                waveOutUnprepareHeader(_device, &_headers[i], (uint)sizeof(WAVEHDR));
                NativeMemory.Free(_headers[i].lpData);
            }
            waveOutClose(_device);
            NativeMemory.Free(_headers);
            _headers = null;
        }
    }
}
