using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace TRTrackerInstaller
{
    /// <summary>
    /// Pure-C# 4-channel NES/GameBoy-style procedural chiptune synthesizer streaming live
    /// 16-bit PCM audio through Windows WinMM (waveOut*). Zero external audio libraries.
    /// Plays an original medieval-tavern jig ("The Traveler's Hearth") in D Dorian with
    /// real-time per-channel visualizer levels and mixed 8-bit UI sound effects.
    /// </summary>
    internal sealed class ChiptuneSynth : IDisposable
    {
        private const int SampleRate = 22050;
        private const int BufferSamples = 1024;
        private const int BufferCount = 3;
        private const int StepsPerBeat = 4; // 16th-note resolution
        private const double Bpm = 136.0;
        private static readonly int SamplesPerStep = (int)((SampleRate * 60.0) / (Bpm * StepsPerBeat));

        // Real-time 0..1 channel output levels for the 4-bar pixel visualizer:
        // [0] Lead Pulse, [1] Lute Arpeggio Pulse, [2] Triangle Bass, [3] Noise Percussion
        public readonly float[] ChannelLevels = new float[4];

        private volatile bool _muted;
        private volatile bool _running;
        private volatile bool _disposed;
        private float _masterVolume = 0.42f;

        private Thread _audioThread;
        private IntPtr _waveOut = IntPtr.Zero;

        // Sequencer state
        private int _stepIndex;
        private int _sampleInStep;
        private double _phase0, _phase1, _phase2;
        private double _vibPhase;
        private float _env0, _env1, _env2, _env3;
        private double _freq0, _freq1, _freq2;
        private int _drumType; // 0=none, 1=kick, 2=snare, 3=hat
        private double _kickFreq;
        private uint _lfsr = 0x7FFF;
        private float _noiseSample;
        private int _noiseCounter;

        // One-shot 8-bit UI SFX overlay (lock-free trigger)
        private readonly object _sfxLock = new object();
        private double[] _sfxNotes;
        private int _sfxNoteIndex;
        private int _sfxSamplesPerNote;
        private int _sfxSamplePos;
        private double _sfxPhase;

        // MIDI note numbers (0 = rest, -1 = sustain previous note)
        // 128 steps = 8 bars of 16th notes in D Dorian (D E F G A B C), medieval tavern jig!
        private static readonly int[] LeadTrack = new int[]
        {
            // Bar 1 (Dm)
            62, -1, 65, 69,  74, -1, 72, 69,  72, -1, 69, 65,  67, -1, 65, 62,
            // Bar 2 (C)
            60, -1, 64, 67,  72, -1, 74, 72,  69, -1, 67, 64,  62, -1,  0,  0,
            // Bar 3 (Dm -> F)
            62, -1, 65, 69,  74, -1, 76, 77,  76, -1, 74, 72,  74, -1, 69,  0,
            // Bar 4 (Am -> C -> Dm turnaround)
            72, -1, 74, 72,  69, -1, 67, 65,  64, -1, 67, 64,  62, -1, -1,  0,
            // Bar 5 (B section: bright F -> G tavern chorus!)
            77, -1, 77, 76,  74, -1, 72, 69,  74, -1, 76, 74,  72, -1, 69,  0,
            // Bar 6 (C -> G)
            72, -1, 74, 76,  79, -1, 76, 74,  72, -1, 69, 67,  69, -1,  0,  0,
            // Bar 7 (Dm -> F -> G climb)
            74, -1, 72, 69,  72, -1, 74, 76,  77, -1, 76, 74,  76, -1, 72,  0,
            // Bar 8 (A7/C -> Dm cadence)
            74, 72, 69, 67,  65, 67, 69, 65,  64, -1, 60, 64,  62, -1, -1,  0
        };

        // Lute-style fast 16th-note broken-chord arpeggio (12.5% thin pulse)
        private static readonly int[] ArpTrack = new int[]
        {
            // Bar 1 (Dm)
            50, 57, 62, 57,  50, 57, 62, 57,  50, 57, 62, 57,  50, 57, 62, 57,
            // Bar 2 (C)
            48, 55, 60, 55,  48, 55, 60, 55,  48, 55, 60, 55,  50, 57, 62,  0,
            // Bar 3 (Dm -> F)
            50, 57, 62, 57,  53, 57, 65, 57,  55, 59, 62, 59,  50, 57, 62, 57,
            // Bar 4 (C -> Am -> Dm)
            48, 55, 60, 55,  45, 52, 57, 52,  48, 52, 55, 52,  50, 57, 62,  0,
            // Bar 5 (F -> Dm)
            53, 57, 60, 57,  53, 57, 60, 57,  50, 57, 62, 57,  50, 57, 62, 57,
            // Bar 6 (C -> G)
            48, 55, 60, 55,  48, 55, 60, 55,  55, 59, 62, 59,  45, 52, 57,  0,
            // Bar 7 (Dm -> F -> G)
            50, 57, 62, 57,  53, 57, 60, 57,  55, 59, 62, 59,  48, 55, 60, 55,
            // Bar 8 (Dm -> C -> Dm)
            50, 57, 62, 57,  53, 57, 60, 57,  48, 55, 60, 55,  50, 57, 62,  0
        };

        // Bouncy medieval root-fifth Triangle Bass
        private static readonly int[] BassTrack = new int[]
        {
            // Bar 1
            38, -1,  0, 45,  38, -1, 45,  0,  38, -1,  0, 45,  38, 40, 41, 43,
            // Bar 2
            36, -1,  0, 43,  36, -1, 43,  0,  36, -1, 43, 40,  38, -1,  0, 45,
            // Bar 3
            38, -1,  0, 45,  41, -1,  0, 48,  43, -1,  0, 43,  38, -1, 45,  0,
            // Bar 4
            36, -1,  0, 43,  33, -1,  0, 40,  36, -1, 40, 43,  38, -1,  0,  0,
            // Bar 5
            41, -1,  0, 48,  41, -1, 48,  0,  38, -1,  0, 45,  38, -1, 45,  0,
            // Bar 6
            36, -1,  0, 43,  36, -1, 43,  0,  43, -1, 47, 43,  45, -1, 43, 40,
            // Bar 7
            38, -1,  0, 45,  41, -1,  0, 48,  43, -1,  0, 50,  48, -1, 43,  0,
            // Bar 8
            38, -1, 45,  0,  41, -1, 45,  0,  36, -1, 43, 40,  38, -1, -1,  0
        };

        // 16-step repeating tavern percussion pattern: 1=kick, 2=snare, 3=tambourine/hat
        private static readonly int[] DrumPattern = new int[]
        {
            1, 0, 3, 0,  2, 0, 3, 1,  1, 0, 3, 0,  2, 3, 1, 3
        };

        public bool IsMuted
        {
            get { return _muted; }
            set
            {
                _muted = value;
                if (value)
                {
                    ChannelLevels[0] = 0f;
                    ChannelLevels[1] = 0f;
                    ChannelLevels[2] = 0f;
                    ChannelLevels[3] = 0f;
                }
            }
        }

        public void Start()
        {
            if (_running || _disposed) return;
            _running = true;
            _audioThread = new Thread(AudioLoop);
            _audioThread.IsBackground = true;
            _audioThread.Name = "TRChiptuneSynth";
            _audioThread.Start();
        }

        public void PlayHoverSfx()
        {
            if (_muted) return;
            TriggerSfx(new double[] { 880.0 }, 22);
        }

        public void PlayClickSfx()
        {
            if (_muted) return;
            TriggerSfx(new double[] { 587.33, 880.0 }, 38);
        }

        public void PlaySuccessSfx()
        {
            if (_muted) return;
            // Heroic 8-bit tavern level-up arpeggio (D5 F#5 A5 D6)
            TriggerSfx(new double[] { 587.33, 739.99, 880.0, 1174.66, 1174.66 }, 85);
        }

        public void PlayErrorSfx()
        {
            if (_muted) return;
            TriggerSfx(new double[] { 220.0, 164.81 }, 95);
        }

        private void TriggerSfx(double[] notes, int msPerNote)
        {
            lock (_sfxLock)
            {
                _sfxNotes = notes;
                _sfxNoteIndex = 0;
                _sfxSamplesPerNote = Math.Max(64, (SampleRate * msPerNote) / 1000);
                _sfxSamplePos = 0;
                _sfxPhase = 0.0;
            }
        }

        private static double MidiToFreq(int midi)
        {
            return 440.0 * Math.Pow(2.0, (midi - 69) / 12.0);
        }

        private void AdvanceStep()
        {
            int idx = _stepIndex % LeadTrack.Length;
            int n0 = LeadTrack[idx];
            if (n0 > 0)
            {
                _freq0 = MidiToFreq(n0);
                _env0 = 1.0f;
                _vibPhase = 0.0;
            }
            else if (n0 == 0)
            {
                _env0 *= 0.25f;
            }

            int n1 = ArpTrack[idx];
            if (n1 > 0)
            {
                _freq1 = MidiToFreq(n1);
                _env1 = 0.72f;
            }
            else if (n1 == 0)
            {
                _env1 = 0f;
            }

            int n2 = BassTrack[idx];
            if (n2 > 0)
            {
                _freq2 = MidiToFreq(n2);
                _env2 = 1.0f;
            }
            else if (n2 == 0)
            {
                _env2 = 0f;
            }

            int drum = DrumPattern[idx % DrumPattern.Length];
            _drumType = drum;
            if (drum == 1)
            {
                _env3 = 0.95f;
                _kickFreq = 165.0;
            }
            else if (drum == 2)
            {
                _env3 = 0.85f;
            }
            else if (drum == 3)
            {
                _env3 = 0.42f;
            }
            else
            {
                _env3 = 0f;
            }

            _stepIndex = (_stepIndex + 1) % LeadTrack.Length;
        }

        private void FillBuffer(short[] pcm)
        {
            if (_muted)
            {
                Array.Clear(pcm, 0, pcm.Length);
                ChannelLevels[0] = 0f;
                ChannelLevels[1] = 0f;
                ChannelLevels[2] = 0f;
                ChannelLevels[3] = 0f;
                return;
            }

            float peak0 = 0f, peak1 = 0f, peak2 = 0f, peak3 = 0f;

            for (int i = 0; i < pcm.Length; i++)
            {
                if (_sampleInStep <= 0)
                {
                    AdvanceStep();
                    _sampleInStep = SamplesPerStep;
                }
                _sampleInStep--;

                // Channel 0: Lead Pulse (25% duty + subtle vibrato)
                float c0 = 0f;
                if (_env0 > 0.005f && _freq0 > 1.0)
                {
                    _vibPhase += (2.0 * Math.PI * 5.8) / SampleRate;
                    double f = _freq0 * (1.0 + 0.0045 * Math.Sin(_vibPhase));
                    _phase0 += f / SampleRate;
                    if (_phase0 >= 1.0) _phase0 -= 1.0;
                    c0 = (_phase0 < 0.25 ? 1f : -1f) * _env0 * 0.34f;
                    _env0 *= 0.99945f;
                }

                // Channel 1: Lute Arpeggio Pulse (12.5% duty, snappy pluck)
                float c1 = 0f;
                if (_env1 > 0.005f && _freq1 > 1.0)
                {
                    _phase1 += _freq1 / SampleRate;
                    if (_phase1 >= 1.0) _phase1 -= 1.0;
                    c1 = (_phase1 < 0.125 ? 1f : -1f) * _env1 * 0.20f;
                    _env1 *= 0.9987f;
                }

                // Channel 2: 4-bit quantized NES Triangle Bass
                float c2 = 0f;
                if (_env2 > 0.005f && _freq2 > 1.0)
                {
                    _phase2 += _freq2 / SampleRate;
                    if (_phase2 >= 1.0) _phase2 -= 1.0;
                    float tri = _phase2 < 0.5 ? (float)(4.0 * _phase2 - 1.0) : (float)(3.0 - 4.0 * _phase2);
                    // Quantize to 16 steps for authentic 4-bit NES warmth
                    tri = (float)(Math.Round(tri * 7.0) / 7.0);
                    c2 = tri * _env2 * 0.42f;
                    _env2 *= 0.9996f;
                }

                // Channel 3: Percussion (LFSR noise + pitch-swept kick)
                float c3 = 0f;
                if (_env3 > 0.005f)
                {
                    if (_drumType == 1)
                    {
                        _kickFreq *= 0.9965;
                        if (_kickFreq < 42.0) _kickFreq = 42.0;
                        c3 = (float)Math.Sin(_sampleInStep * _kickFreq * 0.00028) * _env3 * 0.38f;
                        _env3 *= 0.9972f;
                    }
                    else
                    {
                        int div = (_drumType == 2) ? 6 : 2;
                        if (++_noiseCounter >= div)
                        {
                            _noiseCounter = 0;
                            uint bit = ((_lfsr ^ (_lfsr >> 1)) & 1u);
                            _lfsr = (_lfsr >> 1) | (bit << 14);
                            _noiseSample = ((_lfsr & 1u) != 0) ? 1f : -1f;
                        }
                        c3 = _noiseSample * _env3 * (_drumType == 2 ? 0.22f : 0.14f);
                        _env3 *= (_drumType == 2) ? 0.9965f : 0.9925f;
                    }
                }

                // Mix UI SFX overlay
                float sfx = SampleSfx();

                float abs0 = c0 >= 0f ? c0 : -c0;
                float abs1 = c1 >= 0f ? c1 : -c1;
                float abs2 = c2 >= 0f ? c2 : -c2;
                float abs3 = c3 >= 0f ? c3 : -c3;
                if (abs0 > peak0) peak0 = abs0;
                if (abs1 > peak1) peak1 = abs1;
                if (abs2 > peak2) peak2 = abs2;
                if (abs3 > peak3) peak3 = abs3;

                float mixed = (c0 + c1 + c2 + c3 + sfx) * _masterVolume;
                if (mixed > 0.98f) mixed = 0.98f;
                else if (mixed < -0.98f) mixed = -0.98f;

                pcm[i] = (short)(mixed * 32767f);
            }

            // Smooth visualizer levels for the UI
            ChannelLevels[0] = Clamp01(peak0 * 3.0f);
            ChannelLevels[1] = Clamp01(peak1 * 4.8f);
            ChannelLevels[2] = Clamp01(peak2 * 2.5f);
            ChannelLevels[3] = Clamp01(peak3 * 3.8f);
        }

        private float SampleSfx()
        {
            double[] notes = _sfxNotes;
            if (notes == null) return 0f;

            lock (_sfxLock)
            {
                if (_sfxNotes == null || _sfxNoteIndex >= _sfxNotes.Length)
                {
                    _sfxNotes = null;
                    return 0f;
                }
                double freq = _sfxNotes[_sfxNoteIndex];
                _sfxPhase += freq / SampleRate;
                if (_sfxPhase >= 1.0) _sfxPhase -= 1.0;

                float env = 1.0f - ((float)_sfxSamplePos / (float)_sfxSamplesPerNote);
                float sample = (_sfxPhase < 0.5 ? 1f : -1f) * env * 0.42f;

                _sfxSamplePos++;
                if (_sfxSamplePos >= _sfxSamplesPerNote)
                {
                    _sfxSamplePos = 0;
                    _sfxNoteIndex++;
                    if (_sfxNoteIndex >= _sfxNotes.Length) _sfxNotes = null;
                }
                return sample;
            }
        }

        private static float Clamp01(float v)
        {
            if (v < 0f) return 0f;
            if (v > 1f) return 1f;
            return v;
        }

        private void AudioLoop()
        {
            WAVEFORMATEX fmt = new WAVEFORMATEX();
            fmt.wFormatTag = 1; // PCM
            fmt.nChannels = 1;
            fmt.nSamplesPerSec = SampleRate;
            fmt.wBitsPerSample = 16;
            fmt.nBlockAlign = 2;
            fmt.nAvgBytesPerSec = SampleRate * 2;
            fmt.cbSize = 0;

            AutoResetEvent doneEvent = new AutoResetEvent(false);
            GCHandle[] dataHandles = new GCHandle[BufferCount];
            GCHandle[] hdrHandles = new GCHandle[BufferCount];
            short[][] buffers = new short[BufferCount][];
            WAVEHDR[] headers = new WAVEHDR[BufferCount];

            try
            {
                int res = waveOutOpen(out _waveOut, -1, ref fmt, doneEvent.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CALLBACK_EVENT);
                if (res != 0 || _waveOut == IntPtr.Zero)
                {
                    // No audio device available; still tick visualizer gently in silence.
                    return;
                }

                int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
                for (int i = 0; i < BufferCount; i++)
                {
                    buffers[i] = new short[BufferSamples];
                    dataHandles[i] = GCHandle.Alloc(buffers[i], GCHandleType.Pinned);
                    headers[i] = new WAVEHDR();
                    headers[i].lpData = dataHandles[i].AddrOfPinnedObject();
                    headers[i].dwBufferLength = (uint)(BufferSamples * 2);
                    hdrHandles[i] = GCHandle.Alloc(headers[i], GCHandleType.Pinned);
                    waveOutPrepareHeader(_waveOut, hdrHandles[i].AddrOfPinnedObject(), (uint)hdrSize);
                    FillBuffer(buffers[i]);
                    waveOutWrite(_waveOut, hdrHandles[i].AddrOfPinnedObject(), (uint)hdrSize);
                }

                while (_running && !_disposed)
                {
                    doneEvent.WaitOne(40);
                    for (int i = 0; i < BufferCount; i++)
                    {
                        if (!_running || _disposed) break;
                        WAVEHDR h = (WAVEHDR)Marshal.PtrToStructure(hdrHandles[i].AddrOfPinnedObject(), typeof(WAVEHDR));
                        if ((h.dwFlags & WHDR_DONE) != 0)
                        {
                            FillBuffer(buffers[i]);
                            waveOutWrite(_waveOut, hdrHandles[i].AddrOfPinnedObject(), (uint)hdrSize);
                        }
                    }
                }
            }
            catch
            {
                // Audio should never crash the installer.
            }
            finally
            {
                if (_waveOut != IntPtr.Zero)
                {
                    try { waveOutReset(_waveOut); } catch { }
                    int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
                    for (int i = 0; i < BufferCount; i++)
                    {
                        if (hdrHandles[i].IsAllocated)
                        {
                            try { waveOutUnprepareHeader(_waveOut, hdrHandles[i].AddrOfPinnedObject(), (uint)hdrSize); } catch { }
                            hdrHandles[i].Free();
                        }
                        if (dataHandles[i].IsAllocated) dataHandles[i].Free();
                    }
                    try { waveOutClose(_waveOut); } catch { }
                    _waveOut = IntPtr.Zero;
                }
                else
                {
                    for (int i = 0; i < BufferCount; i++)
                    {
                        if (hdrHandles[i].IsAllocated) hdrHandles[i].Free();
                        if (dataHandles[i].IsAllocated) dataHandles[i].Free();
                    }
                }
                doneEvent.Dispose();
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _running = false;
            if (_audioThread != null && _audioThread.IsAlive)
            {
                try { _audioThread.Join(300); } catch { }
            }
        }

        private const int CALLBACK_EVENT = 0x00050000;
        private const uint WHDR_DONE = 0x00000001;

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEFORMATEX
        {
            public ushort wFormatTag;
            public ushort nChannels;
            public uint nSamplesPerSec;
            public uint nAvgBytesPerSec;
            public ushort nBlockAlign;
            public ushort wBitsPerSample;
            public ushort cbSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEHDR
        {
            public IntPtr lpData;
            public uint dwBufferLength;
            public uint dwBytesRecorded;
            public IntPtr dwUser;
            public uint dwFlags;
            public uint dwLoops;
            public IntPtr lpNext;
            public IntPtr reserved;
        }

        [DllImport("winmm.dll")]
        private static extern int waveOutOpen(out IntPtr hWaveOut, int uDeviceID, ref WAVEFORMATEX lpFormat, IntPtr dwCallback, IntPtr dwInstance, int fdwOpen);

        [DllImport("winmm.dll")]
        private static extern int waveOutPrepareHeader(IntPtr hWaveOut, IntPtr lpWaveOutHdr, uint uSize);

        [DllImport("winmm.dll")]
        private static extern int waveOutUnprepareHeader(IntPtr hWaveOut, IntPtr lpWaveOutHdr, uint uSize);

        [DllImport("winmm.dll")]
        private static extern int waveOutWrite(IntPtr hWaveOut, IntPtr lpWaveOutHdr, uint uSize);

        [DllImport("winmm.dll")]
        private static extern int waveOutReset(IntPtr hWaveOut);

        [DllImport("winmm.dll")]
        private static extern int waveOutClose(IntPtr hWaveOut);
    }
}
