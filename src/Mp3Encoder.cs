using System;
using System.IO;
using System.Runtime.InteropServices;

namespace DCClipper
{
    // Media Foundation interop: just enough to push PCM through Windows' built-in MP3 encoder.

    [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMFMediaType
    {
        void _GetItem(); void _GetItemType(); void _CompareItem(); void _Compare();
        void _GetUINT32(); void _GetUINT64(); void _GetDouble(); void _GetGUID();
        void _GetStringLength(); void _GetString(); void _GetAllocatedString();
        void _GetBlobSize(); void _GetBlob(); void _GetAllocatedBlob(); void _GetUnknown();
        void _SetItem(); void _DeleteItem(); void _DeleteAllItems();
        void SetUINT32([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, int value);
        void SetUINT64([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, long value);
        void _SetDouble();
        void SetGUID([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, [In, MarshalAs(UnmanagedType.LPStruct)] Guid value);
    }

    [ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMFMediaBuffer
    {
        void Lock(out IntPtr buffer, out int maxLength, out int currentLength);
        void Unlock();
        void GetCurrentLength(out int length);
        void SetCurrentLength(int length);
        void GetMaxLength(out int length);
    }

    [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMFSample
    {
        void _GetItem(); void _GetItemType(); void _CompareItem(); void _Compare();
        void _GetUINT32(); void _GetUINT64(); void _GetDouble(); void _GetGUID();
        void _GetStringLength(); void _GetString(); void _GetAllocatedString();
        void _GetBlobSize(); void _GetBlob(); void _GetAllocatedBlob(); void _GetUnknown();
        void _SetItem(); void _DeleteItem(); void _DeleteAllItems();
        void _SetUINT32(); void _SetUINT64(); void _SetDouble(); void _SetGUID();
        void _SetString(); void _SetBlob(); void _SetUnknown();
        void _LockStore(); void _UnlockStore(); void _GetCount(); void _GetItemByIndex(); void _CopyAllItems();
        void _GetSampleFlags(); void _SetSampleFlags();
        void _GetSampleTime();
        void SetSampleTime(long time);
        void _GetSampleDuration();
        void SetSampleDuration(long duration);
        void _GetBufferCount(); void _GetBufferByIndex(); void _ConvertToContiguousBuffer();
        void AddBuffer(IMFMediaBuffer buffer);
    }

    [ComImport, Guid("3137f1cd-fe5e-4805-a5d8-fb477448cb3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMFSinkWriter
    {
        void AddStream(IMFMediaType targetMediaType, out int streamIndex);
        void SetInputMediaType(int streamIndex, IMFMediaType inputMediaType, IntPtr encodingParameters);
        void BeginWriting();
        void WriteSample(int streamIndex, IMFSample sample);
        void SendStreamTick(int streamIndex, long timestamp);
        void PlaceMarker(int streamIndex, IntPtr context);
        void NotifyEndOfSegment(int streamIndex);
        void Flush(int streamIndex);
        void DoFinalize();
    }

    internal static class Mp3Encoder
    {
        [DllImport("mfplat.dll", ExactSpelling = true, PreserveSig = false)] static extern void MFStartup(int version, int flags);
        [DllImport("mfplat.dll", ExactSpelling = true, PreserveSig = false)] static extern void MFCreateMediaType(out IMFMediaType mediaType);
        [DllImport("mfplat.dll", ExactSpelling = true, PreserveSig = false)] static extern void MFCreateSample(out IMFSample sample);
        [DllImport("mfplat.dll", ExactSpelling = true, PreserveSig = false)] static extern void MFCreateMemoryBuffer(int maxLength, out IMFMediaBuffer buffer);
        [DllImport("mfreadwrite.dll", ExactSpelling = true, PreserveSig = false)]
        static extern void MFCreateSinkWriterFromURL([MarshalAs(UnmanagedType.LPWStr)] string url, IntPtr byteStream, IntPtr attributes, out IMFSinkWriter writer);

        static readonly Guid MF_MT_MAJOR_TYPE = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
        static readonly Guid MF_MT_SUBTYPE = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        static readonly Guid MF_MT_AUDIO_NUM_CHANNELS = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a");
        static readonly Guid MF_MT_AUDIO_SAMPLES_PER_SECOND = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
        static readonly Guid MF_MT_AUDIO_AVG_BYTES_PER_SECOND = new Guid("1aab75c8-cfef-451c-ab95-ac034b8e1731");
        static readonly Guid MF_MT_AUDIO_BLOCK_ALIGNMENT = new Guid("322de230-9eeb-43bd-ab7a-ff412251541d");
        static readonly Guid MF_MT_AUDIO_BITS_PER_SAMPLE = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
        static readonly Guid MFMediaType_Audio = new Guid("73647561-0000-0010-8000-00AA00389B71");
        static readonly Guid MFAudioFormat_PCM = new Guid("00000001-0000-0010-8000-00AA00389B71");
        static readonly Guid MFAudioFormat_MP3 = new Guid("00000055-0000-0010-8000-00AA00389B71");

        static readonly object startLock = new object();
        static bool started;

        static void EnsureStarted()
        {
            lock (startLock)
            {
                if (started) return;
                MFStartup(0x00020070, 0);
                started = true;
            }
        }

        static readonly int[] Bitrates = { 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320 };

        static int NearestBitrate(int kbps)
        {
            int best = 128;
            int bestDiff = int.MaxValue;
            foreach (int b in Bitrates)
            {
                int d = Math.Abs(b - kbps);
                if (d < bestDiff) { bestDiff = d; best = b; }
            }
            return best;
        }

        /// <summary>Encodes 16-bit PCM (32/44.1/48 kHz, mono/stereo) to an MP3 file. Call off the UI thread.</summary>
        public static void Encode(short[] pcm, int channels, int rate, int bitrateKbps, string path)
        {
            EnsureStarted();
            if (File.Exists(path)) File.Delete(path);
            bitrateKbps = NearestBitrate(bitrateKbps);

            IMFSinkWriter writer;
            MFCreateSinkWriterFromURL(path, IntPtr.Zero, IntPtr.Zero, out writer);
            IMFMediaType outType = null, inType = null;
            try
            {
                MFCreateMediaType(out outType);
                outType.SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Audio);
                outType.SetGUID(MF_MT_SUBTYPE, MFAudioFormat_MP3);
                outType.SetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND, rate);
                outType.SetUINT32(MF_MT_AUDIO_NUM_CHANNELS, channels);
                outType.SetUINT32(MF_MT_AUDIO_AVG_BYTES_PER_SECOND, bitrateKbps * 1000 / 8);
                outType.SetUINT32(MF_MT_AUDIO_BLOCK_ALIGNMENT, 1);
                int stream;
                writer.AddStream(outType, out stream);

                MFCreateMediaType(out inType);
                inType.SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Audio);
                inType.SetGUID(MF_MT_SUBTYPE, MFAudioFormat_PCM);
                inType.SetUINT32(MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
                inType.SetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND, rate);
                inType.SetUINT32(MF_MT_AUDIO_NUM_CHANNELS, channels);
                inType.SetUINT32(MF_MT_AUDIO_BLOCK_ALIGNMENT, channels * 2);
                inType.SetUINT32(MF_MT_AUDIO_AVG_BYTES_PER_SECOND, rate * channels * 2);
                writer.SetInputMediaType(stream, inType, IntPtr.Zero);

                writer.BeginWriting();
                int totalFrames = pcm.Length / channels;
                int chunk = rate / 10;
                long time = 0;
                for (int f = 0; f < totalFrames; f += chunk)
                {
                    int n = Math.Min(chunk, totalFrames - f);
                    int bytes = n * channels * 2;
                    IMFMediaBuffer buffer;
                    MFCreateMemoryBuffer(bytes, out buffer);
                    IMFSample sample = null;
                    try
                    {
                        IntPtr p;
                        int max, cur;
                        buffer.Lock(out p, out max, out cur);
                        Marshal.Copy(pcm, f * channels, p, n * channels);
                        buffer.Unlock();
                        buffer.SetCurrentLength(bytes);
                        MFCreateSample(out sample);
                        sample.AddBuffer(buffer);
                        long dur = (long)n * 10000000L / rate;
                        sample.SetSampleTime(time);
                        sample.SetSampleDuration(dur);
                        writer.WriteSample(stream, sample);
                        time += dur;
                    }
                    finally
                    {
                        if (sample != null) Marshal.ReleaseComObject(sample);
                        Marshal.ReleaseComObject(buffer);
                    }
                }
                writer.DoFinalize();
            }
            finally
            {
                if (inType != null) Marshal.ReleaseComObject(inType);
                if (outType != null) Marshal.ReleaseComObject(outType);
                Marshal.ReleaseComObject(writer);
            }
        }
    }
}
