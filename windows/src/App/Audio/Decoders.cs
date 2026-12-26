using System;
using System.IO;
using System.Runtime.InteropServices;
using SoriAmp.Interop;

namespace SoriAmp.Audio
{
    /// 소리 원본. 32비트 부동소수점, 채널이 번갈아 놓인(interleaved) 형식으로 내놓음
    interface IDecoder : IDisposable
    {
        int SampleRate { get; }
        int Channels { get; }
        /// 원본의 비트 깊이. 손실 압축(mp3·aac)이나 알 수 없으면 0
        int BitDepth { get; }
        /// 전체 길이(프레임). 모르면 0
        long LengthFrames { get; }
        /// frames개까지 채우고 채운 프레임 수를 돌려줌. 지금은 줄 것이 없으면 0, 끝났으면 -1
        int Read(float[] buffer, int frames);
        void Seek(long frame);
    }

    /// Windows 내장 디코더(Media Foundation)로 푸는 로컬 파일
    /// MTA 스레드에서 만들고 써야 COM 호출이 스레드 사이에서 마샬링되지 않음
    sealed class MFDecoder : IDecoder
    {
        IMFSourceReader reader;
        float[] pending = new float[0];
        int pendingPos, pendingLen;
        long skipUntil = -1;
        bool ended;

        public int SampleRate { get; private set; }
        public int Channels { get; private set; }
        public int BitDepth { get; private set; }
        public long LengthFrames { get; private set; }
        public double Duration => SampleRate > 0 ? (double)LengthFrames / SampleRate : 0;

        public MFDecoder(string path)
        {
            MF.EnsureStarted();
            MF.MFCreateSourceReaderFromURL(path, IntPtr.Zero, out reader);
            try
            {
                Check(reader.SetStreamSelection(MF.AllStreams, false));
                Check(reader.SetStreamSelection(MF.FirstAudioStream, true));

                // 원본 형식: 무손실 형식일 때만 비트 깊이를 보여 줌
                if (reader.GetNativeMediaType(MF.FirstAudioStream, 0, out IMFMediaType native) == 0)
                {
                    Guid k = MF.MT_SUBTYPE;
                    if (native.GetGUID(ref k, out Guid sub) == 0)
                    {
                        uint d1 = BitConverter.ToUInt32(sub.ToByteArray(), 0);
                        bool lossless = d1 == 0x0001 || d1 == 0x0003 || d1 == 0xF1AC || d1 == 0x6C616361;
                        Guid bk = MF.MT_AUDIO_BITS_PER_SAMPLE;
                        if (lossless && native.GetUINT32(ref bk, out int bits) == 0) BitDepth = bits;
                    }
                    Marshal.ReleaseComObject(native);
                }

                MF.MFCreateMediaType(out IMFMediaType want);
                Guid major = MF.MT_MAJOR_TYPE, audio = MF.MediaTypeAudio, subKey = MF.MT_SUBTYPE, flt = MF.AudioFormatFloat;
                Check(want.SetGUID(ref major, ref audio));
                Check(want.SetGUID(ref subKey, ref flt));
                Check(reader.SetCurrentMediaType(MF.FirstAudioStream, IntPtr.Zero, want));
                Marshal.ReleaseComObject(want);
                ReadFormat();

                Guid dk = MF.PD_DURATION;
                if (reader.GetPresentationAttribute(MF.MediaSource, ref dk, out PropVariant pv) == 0)
                {
                    LengthFrames = (long)Math.Round(pv.lVal / 1e7 * SampleRate);
                    PropVariant.PropVariantClear(ref pv);
                }
                // 열기에는 성공하고도 풀지는 못하는 파일이 있음. 그대로 재생하면 곧바로 끝난 곡이 되므로 앞부분을 풀어 봄
                while (!ended && pendingLen == 0) Fill();
                if (pendingLen == 0 && LengthFrames > 0) throw new IOException("풀 수 없는 파일");
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        void ReadFormat()
        {
            Check(reader.GetCurrentMediaType(MF.FirstAudioStream, out IMFMediaType cur));
            Guid rk = MF.MT_AUDIO_SAMPLES_PER_SECOND, ck = MF.MT_AUDIO_NUM_CHANNELS;
            Check(cur.GetUINT32(ref rk, out int rate));
            Check(cur.GetUINT32(ref ck, out int ch));
            Marshal.ReleaseComObject(cur);
            SampleRate = rate;
            Channels = ch;
            if (rate <= 0 || ch <= 0) throw new IOException("형식을 읽을 수 없음");
        }

        static void Check(int hr)
        {
            if (hr < 0) Marshal.ThrowExceptionForHR(hr);
        }

        public int Read(float[] buffer, int frames)
        {
            if (reader == null) return -1;
            int ch = Channels;
            int filled = 0;
            while (filled < frames)
            {
                if (pendingPos < pendingLen)
                {
                    int n = Math.Min(frames - filled, (pendingLen - pendingPos) / ch);
                    Array.Copy(pending, pendingPos, buffer, filled * ch, n * ch);
                    pendingPos += n * ch;
                    filled += n;
                    continue;
                }
                if (ended || !Fill()) break;
            }
            if (filled == 0 && ended) return -1;
            return filled;
        }

        /// 다음 묶음을 풀어 pending에 둠. 끝이면 false
        bool Fill()
        {
            int hr = reader.ReadSample(MF.FirstAudioStream, 0, out _, out uint flags, out long ts, out IMFSample sample);
            if (hr < 0 || (flags & MF.ReaderfEndOfStream) != 0)
            {
                if (sample != null) Marshal.ReleaseComObject(sample);
                ended = true;
                return false;
            }
            if ((flags & MF.ReaderfCurrentMediaTypeChanged) != 0) ReadFormat();
            if (sample == null) return true;
            try
            {
                if (sample.ConvertToContiguousBuffer(out IMFMediaBuffer buf) != 0) return true;
                try
                {
                    buf.Lock(out IntPtr data, out _, out int len);
                    int count = len / 4;
                    if (pending.Length < count) pending = new float[count];
                    Marshal.Copy(data, pending, 0, count);
                    buf.Unlock();
                    pendingPos = 0;
                    pendingLen = count - count % Channels;
                }
                finally { Marshal.ReleaseComObject(buf); }

                // 탐색 직후에는 목표 위치 앞부분을 버려 샘플 단위로 정확히 맞춤
                if (skipUntil >= 0)
                {
                    long start = (long)Math.Round(ts / 1e7 * SampleRate);
                    long drop = Math.Max(0, skipUntil - start);
                    pendingPos = (int)Math.Min(pendingLen, drop * Channels);
                    skipUntil = -1;
                }
            }
            finally { Marshal.ReleaseComObject(sample); }
            return true;
        }

        public void Seek(long frame)
        {
            if (reader == null) return;
            var pos = PropVariant.FromLong((long)(frame * 1e7 / SampleRate));
            Guid fmt = Guid.Empty;
            reader.SetCurrentPosition(ref fmt, ref pos);
            pendingPos = pendingLen = 0;
            ended = false;
            skipUntil = frame;
        }

        public void Dispose()
        {
            if (reader != null)
            {
                Marshal.ReleaseComObject(reader);
                reader = null;
            }
        }
    }

    /// AIFF·AIFC(비압축·sowt). Media Foundation이 AIFF를 읽지 못해 직접 풂
    sealed class AiffDecoder : IDecoder
    {
        readonly FileStream fs;
        readonly long dataStart;
        readonly bool littleEndian;
        readonly int bytesPerSample;
        long position;
        byte[] raw = new byte[0];

        public int SampleRate { get; }
        public int Channels { get; }
        public int BitDepth { get; }
        public long LengthFrames { get; }

        public AiffDecoder(string path)
        {
            fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            try
            {
                var head = ReadBytes(12);
                string form = Ascii(head, 0, 4), kind = Ascii(head, 8, 4);
                if (form != "FORM" || (kind != "AIFF" && kind != "AIFC")) throw new IOException("AIFF 파일이 아님");
                long ssnd = -1;
                while (fs.Position + 8 <= fs.Length)
                {
                    var ck = ReadBytes(8);
                    string id = Ascii(ck, 0, 4);
                    long size = BE32(ck, 4);
                    long next = fs.Position + size + (size & 1);
                    if (id == "COMM")
                    {
                        var c = ReadBytes((int)Math.Min(size, 64));
                        Channels = (c[0] << 8) | c[1];
                        LengthFrames = BE32(c, 2);
                        BitDepth = (c[6] << 8) | c[7];
                        SampleRate = (int)Math.Round(Extended80(c, 8));
                        if (kind == "AIFC" && c.Length >= 22)
                        {
                            string comp = Ascii(c, 18, 4);
                            if (comp == "sowt") littleEndian = true;
                            else if (comp != "NONE" && comp != "twos") throw new IOException("압축된 AIFC는 지원하지 않음");
                        }
                    }
                    else if (id == "SSND")
                    {
                        var o = ReadBytes(8);
                        ssnd = fs.Position + BE32(o, 0);
                    }
                    fs.Position = next;
                }
                if (ssnd < 0 || Channels <= 0 || SampleRate <= 0 || BitDepth <= 0 || BitDepth > 32)
                    throw new IOException("AIFF 형식을 읽을 수 없음");
                bytesPerSample = (BitDepth + 7) / 8;
                dataStart = ssnd;
                fs.Position = dataStart;
            }
            catch
            {
                fs.Dispose();
                throw;
            }
        }

        byte[] ReadBytes(int n)
        {
            var b = new byte[n];
            int got = 0;
            while (got < n)
            {
                int r = fs.Read(b, got, n - got);
                if (r <= 0) throw new EndOfStreamException();
                got += r;
            }
            return b;
        }

        static string Ascii(byte[] b, int o, int n) => System.Text.Encoding.ASCII.GetString(b, o, n);
        static long BE32(byte[] b, int o) => ((long)b[o] << 24) | ((long)b[o + 1] << 16) | ((long)b[o + 2] << 8) | b[o + 3];

        /// IEEE 754 80비트 확장 실수(AIFF 샘플레이트 칸)
        static double Extended80(byte[] b, int o)
        {
            int exp = ((b[o] & 0x7F) << 8) | b[o + 1];
            ulong mant = 0;
            for (int i = 0; i < 8; i++) mant = (mant << 8) | b[o + 2 + i];
            if (exp == 0 && mant == 0) return 0;
            return mant * Math.Pow(2, exp - 16383 - 63);
        }

        public int Read(float[] buffer, int frames)
        {
            long left = LengthFrames - position;
            if (left <= 0) return -1;
            int n = (int)Math.Min(frames, left);
            int bytes = n * Channels * bytesPerSample;
            if (raw.Length < bytes) raw = new byte[bytes];
            int got = 0;
            while (got < bytes)
            {
                int r = fs.Read(raw, got, bytes - got);
                if (r <= 0) break;
                got += r;
            }
            n = got / (Channels * bytesPerSample);
            if (n == 0) return -1;
            double scale = 1.0 / Math.Pow(2, bytesPerSample * 8 - 1);
            int count = n * Channels;
            for (int i = 0; i < count; i++)
            {
                int p = i * bytesPerSample;
                long v = 0;
                if (littleEndian)
                    for (int k = bytesPerSample - 1; k >= 0; k--) v = (v << 8) | raw[p + k];
                else
                    for (int k = 0; k < bytesPerSample; k++) v = (v << 8) | raw[p + k];
                int shift = 64 - bytesPerSample * 8;
                v = (v << shift) >> shift;   // 부호 확장
                buffer[i] = (float)(v * scale);
            }
            position += n;
            return n;
        }

        public void Seek(long frame)
        {
            position = Math.Max(0, Math.Min(frame, LengthFrames));
            fs.Position = dataStart + position * Channels * bytesPerSample;
        }

        public void Dispose() => fs.Dispose();
    }

    static class DecoderFactory
    {
        public static IDecoder Open(string path)
        {
            string ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
            if (ext == "aif" || ext == "aiff" || ext == "aifc") return new AiffDecoder(path);
            return new MFDecoder(path);
        }
    }
}
