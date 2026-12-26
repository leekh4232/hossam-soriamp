using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using SoriAmp.Core;
using SoriAmp.Interop;

namespace SoriAmp.Audio
{
    enum EngineState { Stopped, Playing, Paused }

    /// 재생 엔진: 디코더 → 10밴드 EQ → 볼륨·밸런스 → WASAPI 출력
    /// 내부 처리는 모두 32비트 부동소수점이고, EQ를 끄고 볼륨 100%면 신호를 건드리지 않음
    /// 공개 메서드는 화면 스레드에서 부르고, 소리 채우기는 출력 스레드에서 돎
    sealed class AudioEngine
    {
        public EngineState State { get; private set; } = EngineState.Stopped;

        // 지금 곡
        IDecoder fileDecoder;          // 로컬 파일이면 그 디코더
        string streamLocation;         // 인터넷 주소나 ffmpeg로 여는 파일이면 그 위치
        int streamRate;
        // 곡이 영상의 한 챕터이면 영상에서 시작하는 시각(초)과 끝에서 자를지. 그 밖의 시각은 모두 챕터 기준임
        double streamStart;
        bool cutsAtEnd;
        StreamDecoder prepared;        // 다음 곡을 위해 미리 띄워 둔 스트림
        bool currentWasPrepared;       // 지금 스트림이 미리 띄워 둔 것인지
        double startSeconds;
        int generation;

        public double Duration { get; private set; }
        public double SourceSampleRate { get; private set; }
        public int SourceChannels { get; private set; }
        public int SourceBitDepth { get; private set; }
        public bool IsLive { get; private set; }

        public bool HasSource => fileDecoder != null || streamLocation != null;
        public bool CanSeek => fileDecoder != null || (streamLocation != null && !IsLive && Duration > 0);

        /// 곡이 끝까지 재생됨
        public Action OnFinish;
        /// 갭리스로 이어 붙인 다음 곡이 시작됨
        public Action OnAdvance;
        public Action<string> OnStreamTitle;
        public Action<string> OnError;
        /// 스트림의 첫 소리를 출력에 넘김. 주소를 연 때와 미리 띄워 둔 스트림인지를 함께 넘김
        public Action<DateTime?, bool> OnStreamStarted;
        /// 재생하려던 스트림이 열리지 않거나 도중에 끊김. 열려던 위치나 끊긴 위치(초)를 함께 넘김
        public Action<string, double> OnOpenFailed;

        /// 출력 장치 샘플레이트를 곡에 맞출지(설정)
        public bool MatchDeviceRate = true;
        /// 출력 장치를 독점할지(설정)
        public bool Exclusive;

        // 출력 스레드와 함께 쓰는 상태. sync로 지킴
        readonly object sync = new object();
        IDecoder current;              // 출력 스레드가 지금 읽는 디코더
        IDecoder queued;               // 갭리스로 이어 붙일 다음 디코더
        NextInfo queuedInfo;
        NextInfo queuedChapter;        // 같은 영상에서 이어 갈 다음 챕터
        long chapterLeft;              // 지금 챕터가 끝날 때까지 남은 프레임 수. 자르지 않으면 0
        NextInfo pendingAdvance;       // 디코더는 넘어갔고 소리가 아직 스피커에 닿지 않은 다음 곡
        int segment;                   // 갭리스로 넘어갈 때마다 1씩 늚
        int reportedSegment;
        long segmentPos;               // 지금 디코더에서 읽은 프레임 위치
        bool sourceEnded;
        bool streamStarted;            // 지금 스트림의 첫 소리를 넘겼는지
        bool finishPosted;
        bool flushPending;             // 출력이 버퍼를 비울 때까지 새 소리를 채우지 않음
        long devWritten;               // 출력에 넘긴 프레임 수(무음 포함)
        long devPlayed;                // 그중 스피커로 나간 프레임 수
        readonly List<Entry> entries = new List<Entry>();
        long playedSrc;                // 스피커로 나간 지점의 원본 위치
        int fillGen;

        struct Entry
        {
            public long DevStart, DevEnd, SrcStart;
            public int Real, Seg;
        }

        sealed class NextInfo
        {
            public double Duration, Rate;
            public int Channels, Bits;
            /// 새 디코더가 아니라 지금 스트림에서 이어지는 챕터이면 영상에서 시작하는 시각(초)
            public double? ChapterStart;
        }

        Output output;
        int graphRate;
        string boundDevice;
        DeviceWatcher watcher;
        DateTime ignoreConfigChangeUntil = DateTime.MinValue;

        // 소리 조절. 출력 스레드가 읽음
        volatile float userVolume = 1, gainFactor = 1, fadeFactor = 1, balance;
        float appliedGain = 1;
        volatile EqParams eq = EqParams.Off;

        // 시각화
        readonly object visLock = new object();
        readonly float[] visRing = new float[1024];
        int visPos;

        public AudioEngine()
        {
            try
            {
                watcher = new DeviceWatcher(() => UIThread.Post(CheckOutput));
            }
            catch { }
        }

        bool checkPending;

        /// 장치가 바뀐 뒤: 소리를 내던 장치가 멈췄거나 써야 할 장치가 달라졌으면 출력을 다시 세우고 같은 위치에서 이어 재생
        /// 기본 출력을 따라가고, 고른 장치가 빠졌다가 돌아오면 그 장치로 돌아감
        void CheckOutput()
        {
            double wait = (ignoreConfigChangeUntil - DateTime.UtcNow).TotalSeconds;
            if (wait > 0)
            {
                // 스스로 장치를 바꾼 직후의 알림은 넘기되, 그사이 정말 바뀐 것을 놓치지 않게 나중에 다시 봄
                if (checkPending) return;
                checkPending = true;
                PlayerController.After(wait + 0.1, () =>
                {
                    checkPending = false;
                    CheckOutput();
                });
                return;
            }
            if (graphRate > 0 && (output == null || !output.Alive || boundDevice != OutputDevice.Target)) RebuildOutput();
        }

        // MARK: 출력

        /// 곡 형식에 맞게 출력과 장치 샘플레이트를 맞춤
        void Prepare(int rate)
        {
            string target = OutputDevice.Target;
            bool wantRate = MatchDeviceRate && !Exclusive && target != null && OutputDevice.RateOf(target) != rate
                            && OutputDevice.Supports(target, rate);
            if (output != null && output.Alive && graphRate == rate && boundDevice == target && !wantRate) return;
            ignoreConfigChangeUntil = DateTime.UtcNow.AddSeconds(1.5);
            StopOutput();
            if (wantRate) OutputDevice.SetRate(target, rate);
            graphRate = rate;
            StartOutput();
        }

        void StartOutput()
        {
            string target = OutputDevice.Target;
            if (target == null)
            {
                output = null;
                OnError?.Invoke("오디오 출력 장치를 찾을 수 없음");
                return;
            }
            if (Exclusive) OutputDevice.Hog(target); else OutputDevice.ReleaseHog();
            boundDevice = target;
            output = new Output(this, target, graphRate, Exclusive);
            output.Start();
        }

        void StopOutput()
        {
            output?.Dispose();
            output = null;
        }

        /// 출력 장치나 독점 모드를 바꾼 뒤 출력을 다시 세움
        public void RebuildOutput()
        {
            ignoreConfigChangeUntil = DateTime.UtcNow.AddSeconds(1.5);
            double t = CurrentTime;
            var was = State;
            StopOutput();
            if (graphRate > 0)
            {
                string target = OutputDevice.Target;
                if (MatchDeviceRate && !Exclusive && target != null) OutputDevice.SetRate(target, graphRate);
                StartOutput();
            }
            if (was == EngineState.Stopped || !HasSource) return;
            Restart(t, was == EngineState.Playing);
        }

        /// 출력 스레드가 장치를 잃었을 때
        internal void OutputFailed(Output o, string message)
        {
            UIThread.Post(() =>
            {
                if (o != output) return;
                if (message == null)
                {
                    CheckOutput();
                    return;
                }
                StopAt(CurrentTime);
                OnError?.Invoke(message);
            });
        }

        /// 독점 모드로 열지 못해 공유 모드로 재생할 때. 옮겨 둔 기본 출력도 돌려놓음
        internal void ExclusiveFailed(string why)
        {
            UIThread.Post(() =>
            {
                OutputDevice.ReleaseHog();
                OnError?.Invoke(why);
            });
        }

        public double OutputRate => output != null && output.IsExclusive ? graphRate : OutputDevice.CurrentRate;

        // MARK: 불러오기

        /// Media Foundation 객체는 MTA 스레드에서 만들고 다루므로, 화면 스레드(STA)에서는 MTA 스레드에 맡겨 실행함
        static void Mta(Action a)
        {
            if (Thread.CurrentThread.GetApartmentState() == ApartmentState.MTA) a();
            else Task.Run(a).Wait();
        }

        static void Free(IDecoder d)
        {
            if (d != null) Mta(d.Dispose);
        }

        /// 디코더를 MTA 스레드에서 열어 출력 스레드와 같은 아파트에 둠
        static IDecoder OpenDecoder(string path)
        {
            try
            {
                return Task.Run(() => DecoderFactory.Open(path)).Result;
            }
            catch (AggregateException e)
            {
                throw e.InnerException ?? e;
            }
        }

        public void LoadFile(string path)
        {
            Stop();
            var d = OpenDecoder(path);
            Free(fileDecoder);
            fileDecoder = d;
            streamLocation = null;
            IsLive = false;
            Duration = d.LengthFrames > 0 ? (double)d.LengthFrames / d.SampleRate : 0;
            SourceSampleRate = d.SampleRate;
            SourceChannels = d.Channels;
            SourceBitDepth = d.BitDepth;
            startSeconds = 0;
            Prepare(d.SampleRate);
        }

        /// 인터넷 주소나 ffmpeg로 여는 파일. live이면 라디오처럼 끝이 없고 탐색할 수 없음
        /// start는 영상에서 이 곡이 시작하는 시각(초)이고, cutsAtEnd이면 duration만큼만 재생함
        public void LoadStream(string location, int sampleRate, int channels, double? duration, bool live,
            double start = 0, bool cutsAtEnd = false)
        {
            Stop();
            streamStart = start;
            this.cutsAtEnd = cutsAtEnd && duration != null;
            Free(fileDecoder);
            fileDecoder = null;
            streamLocation = location;
            streamRate = sampleRate;
            IsLive = live;
            Duration = duration ?? 0;
            SourceSampleRate = sampleRate;
            SourceChannels = channels;
            SourceBitDepth = 0;
            startSeconds = 0;
            Prepare(sampleRate);
        }

        /// 다음에 열 주소에 미리 연결해 앞부분을 풀어 둠. 이미 해 두었으면 그대로 둠. 열지 못했으면 false
        public bool PrepareStream(string location, int sampleRate, double? duration, double start)
        {
            // 오래 세워 둔 연결은 끊겼을 수 있어 새로 띄움
            if (prepared != null && prepared.Location == location && prepared.StartAt == start && DateTime.UtcNow - prepared.CreatedAt < TimeSpan.FromMinutes(10))
                return !prepared.Failed;
            DiscardPrepared();
            var sd = new StreamDecoder(location, sampleRate, duration ?? 0, start);
            try { sd.Start(); } catch { return false; }
            prepared = sd;
            return true;
        }

        public void DiscardPrepared()
        {
            prepared?.Dispose();
            prepared = null;
        }

        /// 미리 띄워 둔 스트림이 지금 열 것과 같으면 꺼내 줌
        StreamDecoder TakePrepared(double from)
        {
            var p = prepared;
            if (p == null || p.Location != streamLocation || p.SampleRate != streamRate || p.StartAt != from || p.Failed) return null;
            prepared = null;
            return p;
        }

        public void Unload()
        {
            Close();
            DiscardPrepared();
        }

        /// 지금 곡을 닫음. 미리 띄워 둔 다음 스트림은 남김
        public void Close()
        {
            Stop();
            Free(fileDecoder);
            fileDecoder = null;
            streamLocation = null;
            Duration = 0;
            SourceSampleRate = 0;
            SourceChannels = 0;
        }

        // MARK: 재생 조작

        public void Play()
        {
            if (!HasSource) return;
            switch (State)
            {
                case EngineState.Paused:
                    bool restart;
                    lock (sync) restart = streamLocation != null && sourceEnded;
                    if (restart) Restart(CurrentTime, true);
                    else
                    {
                        State = EngineState.Playing;
                        output?.SetPaused(false);
                    }
                    break;
                case EngineState.Playing:
                    Restart(0, true);  // Winamp처럼 재생 중에 누르면 처음부터
                    break;
                case EngineState.Stopped:
                    Restart(startSeconds, true);
                    break;
            }
        }

        public void Pause()
        {
            switch (State)
            {
                case EngineState.Playing:
                    State = EngineState.Paused;
                    output?.SetPaused(true);
                    break;
                case EngineState.Paused:
                    Play();
                    break;
            }
        }

        public void Stop()
        {
            generation++;
            lock (sync)
            {
                if (current != null && current != fileDecoder) Free(current);
                current = null;
                Free(queued);
                queued = null;
                queuedInfo = null;
                pendingAdvance = null;
                queuedChapter = null;
                fillGen++;
                flushPending = true;
            }
            output?.Flush(true);
            State = EngineState.Stopped;
            startSeconds = 0;
            ClearVis();
        }

        /// 소리를 낼 수 없어 멈춤. 다시 재생하면 t초부터 이어 감
        void StopAt(double t)
        {
            Stop();
            startSeconds = t;
        }

        /// 불러온 곡을 정해 둔 위치에서 일시정지한 채로 둠
        public void OpenPaused()
        {
            if (HasSource && State == EngineState.Stopped) Restart(startSeconds, false);
        }

        public void Seek(double t)
        {
            if (!CanSeek) return;
            double target = Math.Max(0, Math.Min(t, Math.Max(0, Duration - 0.05)));
            if (State == EngineState.Stopped)
            {
                startSeconds = target;
                return;
            }
            Restart(target, State == EngineState.Playing);
        }

        void Restart(double t, bool play)
        {
            generation++;
            int gen = generation;
            if ((output == null || !output.Alive) && graphRate > 0) StartOutput();
            if (output == null)
            {
                StopAt(t);  // 출력 장치가 없음. StartOutput이 알림
                return;
            }
            startSeconds = t;
            State = play ? EngineState.Playing : EngineState.Paused;
            IDecoder dec;
            if (fileDecoder != null)
            {
                long frame = (long)(t * fileDecoder.SampleRate);
                if (fileDecoder.LengthFrames > 0 && frame >= fileDecoder.LengthFrames)
                {
                    UIThread.Post(() => Finished(gen));
                    return;
                }
                var fd = fileDecoder;
                lock (sync) Mta(() => fd.Seek(frame));
                dec = fileDecoder;
                startSeconds = 0;
            }
            else if (streamLocation != null)
            {
                double from = IsLive ? 0 : streamStart + t;
                var ready = TakePrepared(from);
                currentWasPrepared = ready != null;
                var sd = ready ?? new StreamDecoder(streamLocation, streamRate, IsLive ? 0 : Duration, from);
                sd.OnTitle = title => UIThread.Post(() => { if (generation == gen) OnStreamTitle?.Invoke(title); });
                try
                {
                    if (ready == null) sd.Start();
                }
                catch (Exception e)
                {
                    OnError?.Invoke(e.Message);
                    Stop();
                    return;
                }
                dec = sd;
            }
            else return;

            lock (sync)
            {
                if (current != null && current != fileDecoder && current != dec) Free(current);
                current = dec;
                Free(queued);
                queued = null;
                queuedInfo = null;
                pendingAdvance = null;
                queuedChapter = null;
                chapterLeft = fileDecoder == null && cutsAtEnd ? ChapterFrames(Duration - t) : 0;
                segment = reportedSegment = 0;
                segmentPos = fileDecoder != null ? (long)(t * fileDecoder.SampleRate) : 0;
                playedSrc = segmentPos;
                sourceEnded = false;
                streamStarted = false;
                finishPosted = false;
                entries.Clear();
                fillGen++;
                flushPending = true;
            }
            output?.Flush(false);
            output?.SetPaused(!play);
        }

        void Finished(int gen)
        {
            if (gen != generation) return;
            Stop();
            OnFinish?.Invoke();
        }

        // MARK: 갭리스

        public bool HasQueuedNext { get { lock (sync) return queued != null || pendingAdvance != null; } }

        /// 지금 곡 바로 뒤에 다음 파일을 이어 붙여 곡 사이가 끊기지 않게 함
        /// 형식(샘플레이트·채널)이 지금 곡과 같아야 하며, 다르면 false를 돌려주고 평소처럼 곡이 끝난 뒤 새로 엶
        public bool QueueNext(string path)
        {
            if (State == EngineState.Stopped || fileDecoder == null) return false;
            lock (sync) if (queued != null || current != fileDecoder) return false;
            IDecoder d;
            try { d = OpenDecoder(path); } catch { return false; }
            if (d.SampleRate != fileDecoder.SampleRate || d.Channels != fileDecoder.Channels || d.LengthFrames <= 0)
            {
                Free(d);
                return false;
            }
            lock (sync)
            {
                queued = d;
                queuedInfo = new NextInfo { Duration = (double)d.LengthFrames / d.SampleRate, Rate = d.SampleRate, Channels = d.Channels, Bits = d.BitDepth };
            }
            return true;
        }

        /// 이어 붙인 파일을 뗌. 이미 그 곡의 소리로 넘어갔으면 false
        public bool CancelQueued()
        {
            lock (sync)
            {
                if (queued == null) return false;
                Free(queued);
                queued = null;
                queuedInfo = null;
                return true;
            }
        }

        long ChapterFrames(double seconds) => Math.Max(1, (long)Math.Round(seconds * streamRate));

        /// 지금 챕터가 끝나면 연결을 끊지 않고 같은 영상의 다음 챕터로 이어 가게 함(start가 null이면 챕터 끝에서 멈춤)
        /// 이미 다음 챕터의 소리를 넘겼거나 챕터를 재생하고 있지 않으면 false
        public bool QueueChapter(double? start, double duration)
        {
            lock (sync)
            {
                if (!(current is StreamDecoder) || chapterLeft == 0 || pendingAdvance != null) return false;
                queuedChapter = start == null ? null : new NextInfo { ChapterStart = start, Duration = duration };
                return true;
            }
        }

        /// 이어 붙인 곡의 소리가 스피커에 닿음
        void SegmentDone(int gen)
        {
            if (gen != generation) return;
            NextInfo info;
            IDecoder dec;
            lock (sync)
            {
                info = pendingAdvance;
                pendingAdvance = null;
                dec = current;
            }
            if (info == null) return;
            if (info.ChapterStart is double chapterStart)
            {
                startSeconds = 0;
                streamStart = chapterStart;
                Duration = info.Duration;
                OnAdvance?.Invoke();
                return;
            }
            var old = fileDecoder;
            fileDecoder = dec;
            if (old != null && old != dec) Free(old);
            startSeconds = 0;
            Duration = info.Duration;
            SourceSampleRate = info.Rate;
            SourceChannels = info.Channels;
            SourceBitDepth = info.Bits;
            OnAdvance?.Invoke();
        }

        public double CurrentTime
        {
            get
            {
                if (!HasSource) return 0;
                if (State == EngineState.Stopped) return startSeconds;
                long pos = Interlocked.Read(ref playedSrc);
                double rate = fileDecoder != null ? fileDecoder.SampleRate : streamRate;
                if (rate <= 0) return startSeconds;
                double t = startSeconds + pos / rate;
                return Duration > 0 ? Math.Min(Math.Max(0, t), Duration) : Math.Max(0, t);
            }
        }

        // MARK: 소리 조절

        /// 0~1. 1이면 신호를 그대로 보냄
        public void SetVolume(double v) => userVolume = (float)Math.Max(0, Math.Min(1, v));
        /// 음량 평준화 값. 1이면 손대지 않음
        public void SetGain(double g) => gainFactor = (float)Math.Max(0, Math.Min(1, g));
        /// 취침 타이머가 소리를 줄일 때 쓰는 값(0~1)
        public void SetFade(double f) => fadeFactor = (float)Math.Max(0, Math.Min(1, f));
        /// -1(왼쪽) ~ 1(오른쪽)
        public void SetBalance(double b) => balance = (float)Math.Max(-1, Math.Min(1, b));

        public void SetEQ(bool enabled, double preamp, double[] bands)
        {
            eq = enabled ? new EqParams((double[])bands.Clone(), preamp) : EqParams.Off;
        }

        // MARK: 출력 스레드가 부르는 소리 채우기

        float[] decodeBuf = new float[0];
        Biquad[,] filters;
        EqParams filtersFor;
        int filtersRate;

        /// 스테레오 frames개를 채움. 출력 스레드에서 불림
        /// 갭리스로 곡이 바뀌면 한 버퍼 안에서도 곡마다 위치 기록(Entry)을 따로 남김
        internal void Fill(float[] buf, int frames)
        {
            lock (sync)
            {
                int pos = 0, segStart = 0;
                int gen = generation;
                while (!flushPending && pos < frames && current != null && !sourceEnded)
                {
                    int ch = current.Channels;
                    int want = frames - pos;
                    if (chapterLeft > 0) want = (int)Math.Min(want, chapterLeft);
                    if (decodeBuf.Length < want * ch) decodeBuf = new float[want * ch];
                    int n;
                    try { n = current.Read(decodeBuf, want); }
                    catch { n = -1; }
                    if (n > 0)
                    {
                        ToStereo(decodeBuf, n, ch, buf, pos);
                        pos += n;
                        segmentPos += n;
                        if (!streamStarted && current is StreamDecoder first)
                        {
                            streamStarted = true;
                            Post(gen, () => OnStreamStarted?.Invoke(first.ConnectedAt, currentWasPrepared));
                        }
                        if (chapterLeft > 0 && (chapterLeft -= n) == 0)
                        {
                            // 챕터가 끝남. 이어 갈 챕터가 없으면 영상이 남았어도 곡을 끝냄
                            if (queuedChapter == null) sourceEnded = true;
                            else
                            {
                                NextSegment(buf, segStart, pos, queuedChapter);
                                segStart = pos;
                                chapterLeft = ChapterFrames(queuedChapter.Duration);
                                queuedChapter = null;
                            }
                        }
                        continue;
                    }
                    if (n == 0) break;  // 인터넷 소리가 아직 오지 않음
                    // 지금 디코더가 끝남. 이어 붙인 곡이 있으면 넘어감
                    if (queued != null)
                    {
                        NextSegment(buf, segStart, pos, queuedInfo);
                        segStart = pos;
                        current = queued;
                        queued = null;
                        queuedInfo = null;
                        continue;
                    }
                    sourceEnded = true;
                    if (current is StreamDecoder sd && !sd.Started)
                    {
                        string err = sd.Error;
                        Post(gen, () =>
                        {
                            string message = err != null ? "재생할 수 없음: " + err : "스트림을 열 수 없음";
                            bool wasPlaying = State == EngineState.Playing;
                            double position = startSeconds;
                            Stop();
                            if (wasPlaying) OnOpenFailed?.Invoke(message, position);
                            else OnError?.Invoke(message);
                        });
                    }
                }
                Process(buf, segStart, pos - segStart);
                for (int i = pos * 2; i < frames * 2; i++) buf[i] = 0;
                AddEntry(segStart, frames, pos - segStart);
                devWritten += frames;
            }
        }

        /// 버퍼의 [from, to) 칸에서 지금 곡이 끝나고 그 뒤부터 다음 곡임
        void NextSegment(float[] buf, int from, int to, NextInfo next)
        {
            Process(buf, from, to - from);
            AddEntry(from, to, to - from);
            pendingAdvance = next;
            segment++;
            segmentPos = 0;
        }

        /// 이번 버퍼의 [from, to) 칸이 지금 곡의 어디에 해당하는지 기록. 앞 real칸만 실제 소리이고 나머지는 무음
        void AddEntry(int from, int to, int real)
        {
            entries.Add(new Entry
            {
                DevStart = devWritten + from,
                DevEnd = devWritten + to,
                SrcStart = segmentPos - real,
                Real = real,
                Seg = segment,
            });
        }

        void Post(int gen, Action a) => UIThread.Post(() => { if (gen == generation) a(); });

        /// 출력이 스피커로 내보낸 프레임 수를 알려 줌. 위치·곡 넘김·끝을 여기서 판단함
        internal void Played(long played, int fillGeneration)
        {
            lock (sync)
            {
                if (fillGeneration != fillGen) return;
                devPlayed = played;
                int k = 0;
                while (k < entries.Count - 1 && entries[k].DevEnd <= played) k++;
                if (k > 0) entries.RemoveRange(0, k);
                if (entries.Count == 0) return;
                var e = entries[0];
                long src = e.SrcStart + Math.Max(0, Math.Min(e.Real, played - e.DevStart));
                Interlocked.Exchange(ref playedSrc, src);
                int gen = generation;
                if (e.Seg != reportedSegment && played >= e.DevStart)
                {
                    reportedSegment = e.Seg;
                    UIThread.Post(() => SegmentDone(gen));
                }
                if (sourceEnded && !finishPosted)
                {
                    long lastReal = 0;
                    foreach (var x in entries) if (x.Real > 0) lastReal = Math.Max(lastReal, x.DevStart + x.Real);
                    if (played >= lastReal)
                    {
                        finishPosted = true;
                        bool live = IsLive, stream = current is StreamDecoder;
                        bool started = !(current is StreamDecoder sd) || sd.Started;
                        if (!started) return;  // 열지 못한 스트림은 Fill에서 이미 알림
                        UIThread.Post(() =>
                        {
                            if (gen != generation) return;
                            if (stream && live)
                            {
                                OnError?.Invoke("방송 연결이 끊어짐");
                                Stop();
                                return;
                            }
                            double at = CurrentTime;
                            // 유튜브 곡의 소리가 다 오기 전에 연결이 끊김
                            if (stream && Duration - at > 3 && streamLocation.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                            {
                                Stop();
                                OnOpenFailed?.Invoke("인터넷 연결이 끊어짐", at);
                            }
                            else Finished(gen);
                        });
                    }
                }
            }
        }

        internal bool FlushPending { get { lock (sync) return flushPending; } }

        /// 출력이 버퍼를 비움. 이때부터 새 위치의 소리를 채움. 새 기록 세대를 돌려줌
        internal int AckFlush()
        {
            lock (sync)
            {
                flushPending = false;
                devWritten = 0;
                devPlayed = 0;
                entries.Clear();
                return fillGen;
            }
        }

        static void ToStereo(float[] src, int frames, int ch, float[] dst, int at)
        {
            int o = at * 2;
            if (ch == 2)
            {
                Array.Copy(src, 0, dst, o, frames * 2);
                return;
            }
            if (ch == 1)
            {
                for (int i = 0; i < frames; i++) { dst[o + 2 * i] = src[i]; dst[o + 2 * i + 1] = src[i]; }
                return;
            }
            // 5.1 같은 다채널은 스테레오로 섞음(앞·가운데·뒤를 -3dB로)
            const float k = 0.7071f;
            for (int i = 0; i < frames; i++)
            {
                int s = i * ch;
                float l = src[s], r = src[s + 1];
                if (ch >= 3) { l += k * src[s + 2]; r += k * src[s + 2]; }
                if (ch >= 5) { l += k * src[s + 4]; r += k * src[s + (ch >= 6 ? 5 : 4)]; }
                dst[o + 2 * i] = l * 0.5f;
                dst[o + 2 * i + 1] = r * 0.5f;
            }
        }

        void Process(float[] buf, int offset, int frames)
        {
            if (frames <= 0) return;
            int rate = graphRate;
            var p = eq;
            if (p.Enabled)
            {
                if (filters == null || filtersFor != p || filtersRate != rate)
                {
                    var old = filters;
                    filters = new Biquad[10, 2];
                    for (int b = 0; b < 10; b++)
                        for (int c = 0; c < 2; c++)
                        {
                            filters[b, c] = Biquad.Peaking(EQPreset.Frequencies[b], p.Bands[b], rate);
                            // 값만 바뀌었으면 필터 상태를 이어받아 딸깍 소리를 줄임
                            if (old != null && filtersRate == rate) filters[b, c].CopyState(old[b, c]);
                        }
                    filtersFor = p;
                    filtersRate = rate;
                }
                float pre = (float)Math.Pow(10, p.Preamp / 20);
                int end = (offset + frames) * 2;
                if (p.Preamp != 0)
                    for (int i = offset * 2; i < end; i++) buf[i] *= pre;
                for (int b = 0; b < 10; b++)
                {
                    if (p.Bands[b] == 0 || EQPreset.Frequencies[b] >= rate * 0.49) continue;
                    var fl = filters[b, 0];
                    var fr = filters[b, 1];
                    for (int i = offset * 2; i < end; i += 2)
                    {
                        buf[i] = fl.Run(buf[i]);
                        buf[i + 1] = fr.Run(buf[i + 1]);
                    }
                }
            }
            Capture(buf, offset, frames);

            // 볼륨·평준화·취침 페이드·밸런스. 모두 1이면 손대지 않음
            float target = userVolume * gainFactor * fadeFactor;
            float bal = balance;
            float lk = bal > 0 ? 1 - bal : 1, rk = bal < 0 ? 1 + bal : 1;
            if (target == 1 && appliedGain == 1 && bal == 0) return;
            float g0 = appliedGain;
            float step = (target - g0) / frames;
            for (int i = 0; i < frames; i++)
            {
                float g = g0 + step * (i + 1);
                int s = (offset + i) * 2;
                buf[s] *= g * lk;
                buf[s + 1] *= g * rk;
            }
            appliedGain = target;
        }

        // MARK: 시각화

        void Capture(float[] buf, int offset, int frames)
        {
            lock (visLock)
            {
                for (int i = 0; i < frames; i++)
                {
                    int s = (offset + i) * 2;
                    visRing[visPos] = (buf[s] + buf[s + 1]) * 0.5f;
                    visPos = (visPos + 1) % visRing.Length;
                }
            }
        }

        void ClearVis()
        {
            lock (visLock) Array.Clear(visRing, 0, visRing.Length);
        }

        /// 최근 출력 신호와 그 샘플레이트
        public (float[] Samples, double Rate) VisSnapshot()
        {
            var s = new float[visRing.Length];
            if (State == EngineState.Playing)
            {
                lock (visLock)
                {
                    int n = visRing.Length;
                    for (int i = 0; i < n; i++) s[i] = visRing[(visPos + i) % n];
                }
            }
            return (s, graphRate > 0 ? graphRate : 44100);
        }

        public void Shutdown()
        {
            Stop();
            DiscardPrepared();
            StopOutput();
            Free(fileDecoder);
            fileDecoder = null;
        }

        sealed class EqParams
        {
            public static readonly EqParams Off = new EqParams(null, 0);
            public readonly double[] Bands;
            public readonly double Preamp;
            public bool Enabled => Bands != null;
            public EqParams(double[] bands, double preamp) { Bands = bands; Preamp = preamp; }
        }
    }

    /// 피킹 필터(RBJ). AVAudioUnitEQ의 parametric 밴드와 같게 대역폭 1옥타브
    sealed class Biquad
    {
        double b0, b1, b2, a1, a2;
        double x1, x2, y1, y2;

        public static Biquad Peaking(double freq, double gainDB, double rate)
        {
            var f = new Biquad();
            double a = Math.Pow(10, gainDB / 40);
            double w0 = 2 * Math.PI * freq / rate;
            double sin = Math.Sin(w0), cos = Math.Cos(w0);
            double alpha = sin * Math.Sinh(Math.Log(2) / 2 * 1.0 * w0 / sin);
            double a0 = 1 + alpha / a;
            f.b0 = (1 + alpha * a) / a0;
            f.b1 = -2 * cos / a0;
            f.b2 = (1 - alpha * a) / a0;
            f.a1 = -2 * cos / a0;
            f.a2 = (1 - alpha / a) / a0;
            return f;
        }

        public void CopyState(Biquad o)
        {
            x1 = o.x1; x2 = o.x2; y1 = o.y1; y2 = o.y2;
        }

        public float Run(float x)
        {
            double y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
            x2 = x1; x1 = x;
            y2 = y1; y1 = y;
            return (float)y;
        }
    }
}
