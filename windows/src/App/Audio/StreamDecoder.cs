using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;

namespace SoriAmp.Audio
{
    /// ffmpeg로 인터넷 주소(라디오, 유튜브 오디오)나 Windows가 못 여는 파일(ogg, opus 등)을 풀어
    /// 32비트 부동소수점 스테레오로 넘김. 샘플레이트는 원본 그대로 두고(-ar을 쓰지 않음) 채널만 스테레오로 맞춤
    sealed class StreamDecoder : IDecoder
    {
        public readonly string Location;
        public readonly DateTime CreatedAt = DateTime.UtcNow;
        readonly bool isFile;
        public readonly double StartAt;
        Process process;
        readonly object sync = new object();
        // 읽어 둔 소리. 앞에서 꺼내고 뒤에 붙임
        readonly Queue<float[]> chunks = new Queue<float[]>();
        float[] head;
        int headPos;
        long queuedFrames;
        volatile bool stopped;
        volatile bool readerDone;
        string lastError = "";

        /// 미리 풀어 둘 최대 길이(초). 이보다 많이 쌓이면 읽기를 멈춰 ffmpeg가 기다리게 함
        const double MaxAhead = 6;

        public int SampleRate { get; }
        public int Channels => 2;
        public int BitDepth => 0;
        public long LengthFrames { get; }
        /// 소리를 한 번이라도 받았는지
        public bool Started { get; private set; }
        /// ffmpeg가 주소를 열고 형식을 알아낸 때
        public DateTime? ConnectedAt { get; private set; }
        /// 소리를 하나도 받지 못하고 끝남
        public bool Failed => readerDone && !Started;
        public string Error => lastError.Length > 0 ? lastError : null;
        /// 라디오 방송국이 보내는 현재 곡 제목. 백그라운드 스레드에서 불림
        public Action<string> OnTitle;

        public StreamDecoder(string location, int sampleRate, double duration, double startAt)
        {
            Location = location;
            isFile = !(location.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                       location.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
            SampleRate = sampleRate;
            LengthFrames = duration > 0 ? (long)(duration * sampleRate) : 0;
            StartAt = startAt;
        }

        public void Start()
        {
            string ffmpeg = Tools.Find("ffmpeg") ?? throw new AppException("ffmpeg를 찾을 수 없음");
            // 방송 중에 바뀐 곡 제목은 verbose에서만 알려 줌
            var args = new List<string> { "-nostdin", "-hide_banner", "-nostats", "-loglevel", "verbose" };
            if (StartAt > 0) args.AddRange(new[] { "-ss", StartAt.ToString("0.000", CultureInfo.InvariantCulture) });
            if (!isFile) args.AddRange(new[] { "-reconnect", "1", "-reconnect_streamed", "1", "-reconnect_delay_max", "5" });
            args.AddRange(new[] { "-i", Location, "-vn", "-ac", "2", "-f", "f32le", "-" });

            var p = new Process { StartInfo = Tools.StartInfo(ffmpeg, args) };
            p.Start();
            p.StandardInput.Close();
            process = p;

            var errThread = new Thread(() =>
            {
                try
                {
                    string line;
                    while ((line = p.StandardError.ReadLine()) != null)
                    {
                        if (line.StartsWith("Input #0", StringComparison.Ordinal)) ConnectedAt = DateTime.UtcNow;
                        int k = line.IndexOf("StreamTitle", StringComparison.Ordinal);
                        if (k >= 0)
                        {
                            int colon = line.IndexOf(':', k);
                            if (colon >= 0)
                            {
                                string title = line.Substring(colon + 1).Trim();
                                if (title.Length > 0) OnTitle?.Invoke(title);
                            }
                        }
                        else if (line.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0 && !line.Contains(" decode errors"))  // 끝의 집계 줄은 뺌
                        {
                            lastError = line;
                        }
                    }
                }
                catch { }
            }) { IsBackground = true };
            errThread.Start();

            var readThread = new Thread(() => ReadLoop(p.StandardOutput.BaseStream)) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
            readThread.Start();
        }

        void ReadLoop(Stream s)
        {
            const int chunkFrames = 4096;
            var buf = new byte[chunkFrames * 8];
            int have = 0;
            try
            {
                while (!stopped)
                {
                    while (!stopped && Interlocked.Read(ref queuedFrames) > MaxAhead * SampleRate) Thread.Sleep(40);
                    int r = s.Read(buf, have, buf.Length - have);
                    if (r <= 0) break;
                    have += r;
                    int whole = have / 8;
                    if (whole >= chunkFrames || have == buf.Length) Emit(buf, whole, ref have);
                }
                if (!stopped) Emit(buf, have / 8, ref have);
            }
            catch { }
            readerDone = true;
        }

        void Emit(byte[] buf, int frames, ref int have)
        {
            if (frames <= 0) return;
            var f = new float[frames * 2];
            Buffer.BlockCopy(buf, 0, f, 0, frames * 8);
            int rest = have - frames * 8;
            if (rest > 0) Buffer.BlockCopy(buf, frames * 8, buf, 0, rest);
            have = rest;
            lock (sync) chunks.Enqueue(f);
            Interlocked.Add(ref queuedFrames, frames);
            Started = true;
        }

        public int Read(float[] buffer, int frames)
        {
            int filled = 0;
            lock (sync)
            {
                while (filled < frames)
                {
                    if (head == null || headPos >= head.Length)
                    {
                        if (chunks.Count == 0) break;
                        head = chunks.Dequeue();
                        headPos = 0;
                    }
                    int n = Math.Min(frames - filled, (head.Length - headPos) / 2);
                    Array.Copy(head, headPos, buffer, filled * 2, n * 2);
                    headPos += n * 2;
                    filled += n;
                }
            }
            Interlocked.Add(ref queuedFrames, -filled);
            if (filled == 0 && readerDone) return -1;
            return filled;
        }

        /// 탐색은 ffmpeg를 새 위치로 다시 띄워서 함(AudioEngine이 맡음)
        public void Seek(long frame) { }

        public void Dispose()
        {
            stopped = true;
            try { if (process != null && !process.HasExited) process.Kill(); } catch { }
            process?.Dispose();
            process = null;
        }
    }
}
