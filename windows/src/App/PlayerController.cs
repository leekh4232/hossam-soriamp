using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SoriAmp.Audio;
using SoriAmp.Core;

namespace SoriAmp
{
    enum VisMode { Spectrum, Oscilloscope, Artwork, Off }

    static class VisModes
    {
        public static readonly VisMode[] All = { VisMode.Spectrum, VisMode.Oscilloscope, VisMode.Artwork, VisMode.Off };

        public static string Label(this VisMode m)
        {
            switch (m)
            {
                case VisMode.Spectrum: return "스펙트럼";
                case VisMode.Oscilloscope: return "오실로스코프";
                case VisMode.Artwork: return "앨범 아트";
                default: return "끄기";
            }
        }

        public static string Key(this VisMode m) => m.ToString().ToLowerInvariant();
        public static VisMode FromKey(string k) => All.FirstOrDefault(m => m.Key() == k);
    }

    /// 앱의 상태와 동작을 한곳에 모음. 모든 메서드는 화면 스레드에서 부름
    sealed class PlayerController
    {
        public static readonly PlayerController Shared = new PlayerController();

        public readonly AudioEngine Engine = new AudioEngine();
        public readonly Playlist Playlist = new Playlist();

        /// 화면을 다시 그려야 할 때(재생 상태, 재생목록, 설정, 테마 변경)
        public event Action Changed;

        // MARK: 상태

        double volume = 1;
        public double Volume
        {
            get => volume;
            set { volume = value; Engine.SetVolume(value); Settings.Set("volume", value); OnChanged(); }
        }

        double balance;
        public double Balance
        {
            get => balance;
            set { balance = value; Engine.SetBalance(value); Settings.Set("balance", value); OnChanged(); }
        }

        double[] eqBands = new double[10];
        public double[] EqBands
        {
            get => eqBands;
            set { eqBands = (double[])value.Clone(); ApplyEQ(); }
        }

        public void SetBand(int i, double v)
        {
            eqBands[i] = v;
            ApplyEQ();
        }

        double preamp;
        public double Preamp { get => preamp; set { preamp = value; ApplyEQ(); } }

        bool eqOn = true;
        public bool EqOn { get => eqOn; set { eqOn = value; ApplyEQ(); } }

        bool eqAuto;
        public bool EqAuto { get => eqAuto; set { eqAuto = value; Settings.Set("eqAuto", value); OnChanged(); } }

        /// EQ로 소리를 키우면 그만큼 전체를 낮춰 찌그러짐을 막음
        bool eqHeadroom = true;
        public bool EqHeadroom { get => eqHeadroom; set { eqHeadroom = value; ApplyEQ(); } }

        bool shuffle;
        public bool Shuffle
        {
            get => shuffle;
            set
            {
                shuffle = value;
                if (value) Playlist.ResetShuffle();
                Settings.Set("shuffle", value);
                OnChanged();
            }
        }

        bool repeatOn;
        public bool RepeatOn { get => repeatOn; set { repeatOn = value; Settings.Set("repeat", value); OnChanged(); } }

        VisMode visMode = VisMode.Spectrum;
        public VisMode VisMode { get => visMode; set { visMode = value; Settings.Set("visMode", value.Key()); OnChanged(); } }

        bool showRemaining;
        public bool ShowRemaining { get => showRemaining; set { showRemaining = value; Settings.Set("showRemaining", value); OnChanged(); } }

        bool scrollTitle = true;
        public bool ScrollTitle { get => scrollTitle; set { scrollTitle = value; Settings.Set("scrollTitle", value); OnChanged(); } }

        bool visPeaks = true;
        public bool VisPeaks { get => visPeaks; set { visPeaks = value; Settings.Set("visPeaks", value); OnChanged(); } }

        double visFalloff = 0.6;
        public double VisFalloff { get => visFalloff; set { visFalloff = value; Settings.Set("visFalloff", value); } }

        bool matchDeviceRate = true;
        public bool MatchDeviceRate
        {
            get => matchDeviceRate;
            set
            {
                matchDeviceRate = value;
                Engine.MatchDeviceRate = value;
                Settings.Set("matchDeviceRate", value);
                if (!value) OutputDevice.RestoreOriginal();
                OnChanged();
            }
        }

        /// 형식이 같은 다음 곡을 미리 이어 붙여 곡 사이가 끊기지 않게 함
        bool gapless = true;
        public bool Gapless { get => gapless; set { gapless = value; Settings.Set("gapless", value); OnChanged(); } }

        /// 음량 평준화. 기본은 꺼 둠(원음 그대로)
        ReplayGainMode replayGainMode = ReplayGainMode.Off;
        public ReplayGainMode ReplayGainMode
        {
            get => replayGainMode;
            set { replayGainMode = value; Settings.Set("replayGain", value.ToKey()); ApplyGain(); OnChanged(); }
        }

        /// 출력 장치를 독점해 다른 앱 소리가 섞이지 않게 함
        bool exclusive;
        public bool Exclusive
        {
            get => exclusive;
            set
            {
                exclusive = value;
                Settings.Set("exclusive", value);
                Engine.Exclusive = value;
                if (!value) OutputDevice.ReleaseHog();
                Engine.RebuildOutput();
                OnChanged();
            }
        }

        /// 출력 장치를 바꿈. null이면 시스템 기본 출력을 따라감
        public void SetOutputDevice(string id)
        {
            if (id == OutputDevice.SelectedId) return;
            // 앞 장치의 샘플레이트와 독점을 먼저 풀어 둠
            OutputDevice.RestoreOriginal();
            OutputDevice.ReleaseHog();
            OutputDevice.SelectedId = id;
            Engine.RebuildOutput();
            ShowFlash("출력: " + OutputDevice.DeviceName, 2);
        }

        List<EQPreset> userPresets = new List<EQPreset>();
        public List<EQPreset> UserPresets { get => userPresets; set { userPresets = value; SavePresets(); } }

        /// AUTO가 켜져 있을 때 곡별로 불러올 EQ (파일 경로 → 프리셋)
        Dictionary<string, EQPreset> autoPresets = new Dictionary<string, EQPreset>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, EQPreset> AutoPresets { get => autoPresets; set { autoPresets = value; SavePresets(); } }

        Theme theme = Theme.Base291;
        public Theme Theme { get => theme; set { theme = value; OnChanged(); } }

        /// 재생 중인 곡의 형식
        public int Kbps { get; private set; }
        public int Khz { get; private set; }
        public int Channels { get; private set; }
        /// 라디오 방송국이 보내는 현재 곡 제목
        public string StreamTitle { get; private set; }
        /// 지금 곡의 앨범 아트(없으면 null)
        public Image Artwork { get; private set; }
        int artworkToken;
        /// 곡의 주소나 형식을 알아내 여는 동안 true
        public bool IsOpening { get; private set; }
        /// 여는 중인 곡이 열리면 바로 재생할지. 그동안 누른 일시정지를 기억함
        bool playWhenOpened = true;
        /// 폴더나 유튜브 목록을 읽고 있는 수
        int readingLists;
        public bool IsResolving => IsOpening || readingLists > 0;
        /// 지금 곡의 가사(없으면 null)
        public Lyrics Lyrics { get; private set; }
        ReplayGainValues replayGain;
        int extrasToken;
        /// 갭리스로 이어 붙인 다음 곡과, 이어 붙이기를 이미 시도한 곡
        Guid? gaplessNext;
        Guid? gaplessTriedID;
        // 유튜브 주소 미리 얻기
        bool prefetching;
        DateTime prefetchedAt = DateTime.MinValue;
        readonly HashSet<string> prefetched = new HashSet<string>();
        readonly Dictionary<string, DateTime> prefetchFailed = new Dictionary<string, DateTime>();
        int prefetchFailures;
        DateTime prefetchPausedUntil = DateTime.MinValue;
        Guid? hintID;
        DateTime hintFrom = DateTime.MinValue;
        /// 지금 여는 유튜브 곡의 단계별 시간
        PlayTiming timing;
        /// 주소가 열리지 않거나 끊겨 새로 얻어 다시 여는 곡
        Guid? reopenedID;
        /// 지금 곡을 열거나 탐색한 위치(초). 여기서 더 나아가야 제대로 재생되는 것으로 봄
        double startedAt;

        // 취침 타이머
        public DateTime? SleepAt { get; private set; }
        public bool SleepAfterTrack { get; private set; }
        DateTime? fadeStart;

        // Last.fm 기록용
        Guid? listenID;
        DateTime listenStart = DateTime.UtcNow;
        double listened;
        bool scrobbled;
        bool nowPlayingSent;
        DateTime lastTick = DateTime.UtcNow;

        /// 잠깐 표시할 안내(탐색 위치, 볼륨 값, 오류)
        string flash;
        DateTime flashUntil = DateTime.MinValue;

        public bool IsPlaying => Engine.State == EngineState.Playing;
        public bool IsPaused => Engine.State == EngineState.Paused;
        /// 재생 중이거나 곡이 열리는 대로 재생할 참임
        public bool WantsPlaying => IsPlaying || IsOpening && playWhenOpened;
        public Track CurrentTrack => Playlist.CurrentTrack;

        /// 곡을 새로 열거나 멈출 때마다 늘어남. 늦게 끝난 앞의 열기를 가려냄
        int resolveToken;
        /// 목록을 비울 때마다 늘어남. 늦게 읽은 앞의 목록을 가려냄
        int listToken;

        PlayerController()
        {
            Engine.OnFinish = TrackFinished;
            Engine.OnAdvance = GaplessAdvanced;
            Engine.OnError = msg => ShowFlash(msg, 5);
            Engine.OnStreamStarted = (connected, prepared) =>
            {
                timing?.Finish(connected, prepared);
                timing = null;
            };
            Engine.OnOpenFailed = OpenFailed;
            Engine.OnStreamTitle = title =>
            {
                StreamTitle = title;
                OnChanged();
            };
        }

        public void OnChanged()
        {
            Changed?.Invoke();
            NowPlaying.Shared.Refresh();
        }

        public void ShowFlash(string text, double seconds = 1.5)
        {
            flash = text;
            // 표시 칸에 다 들어가지 않는 글은 끝까지 흐를 만큼 더 보임
            double scroll = text.Length > 20 ? 2.5 + (text.Length - 20) * 0.22 : 0;
            flashUntil = DateTime.UtcNow.AddSeconds(Math.Max(seconds, scroll));
            OnChanged();
        }

        /// 키보드와 휠로 볼륨을 조금 바꿈
        public void NudgeVolume(double delta)
        {
            Volume = Math.Max(0, Math.Min(1, Volume + delta));
            ShowFlash($"볼륨: {(int)Math.Round(Volume * 100)}%");
        }

        /// 표시할 안내. 시간이 지나면 null
        public string ActiveFlash => flash != null && DateTime.UtcNow < flashUntil ? flash : null;

        public double CurrentTime => Engine.CurrentTime;
        public double Duration => Engine.Duration > 0 ? Engine.Duration : (CurrentTrack?.Duration ?? 0);

        /// 메인 창 제목줄에 흐를 글자
        public string MarqueeText
        {
            get
            {
                if (IsResolving) return "불러오는 중…";
                var t = CurrentTrack;
                if (t == null || !(Playlist.CurrentIndex is int i)) return "Hossam SoriAmp";
                string s = $"{i + 1}. {t.DisplayTitle}";
                if (t.Source == TrackSource.Radio && StreamTitle != null) s += " — " + StreamTitle;
                if (t.Duration is double d && d > 0) s += $" ({TimeFormat.Short(d)})";
                return s;
            }
        }

        // MARK: EQ

        void ApplyEQ()
        {
            double headroom = eqHeadroom ? new EQPreset("", 0, eqBands).HeadroomPreamp : 0;
            Engine.SetEQ(eqOn, preamp + headroom, eqBands);
            Settings.Set("eqBands", eqBands.ToArray());
            Settings.Set("preamp", preamp);
            Settings.Set("eqOn", eqOn);
            Settings.Set("eqHeadroom", eqHeadroom);
            OnChanged();
        }

        public void Apply(EQPreset preset)
        {
            eqBands = preset.Bands.ToArray();
            preamp = preset.Preamp;
            ApplyEQ();
        }

        public EQPreset CurrentPreset => new EQPreset("현재", preamp, eqBands);

        /// 지금 EQ 값이 이 프리셋과 같은지(프리셋 메뉴의 체크 표시용). 슬라이더 오차가 있어 조금 너그럽게 비교함
        public bool IsApplied(EQPreset p) =>
            Math.Abs(p.Preamp - preamp) < 0.05 && p.Bands.Zip(eqBands, (a, b) => Math.Abs(a - b) < 0.05).All(x => x);

        void SavePresets()
        {
            Settings.Set("userPresets", userPresets.Select(p => p.ToDict()).ToArray());
            Settings.Set("autoPresets", autoPresets.ToDictionary(kv => kv.Key, kv => (object)kv.Value.ToDict()));
        }

        // MARK: 재생

        public void Play()
        {
            if (IsOpening) playWhenOpened = true;
            else if (Engine.HasSource) Engine.Play();
            else if (!Playlist.IsEmpty)
            {
                PlayIndex(Playlist.CurrentIndex ?? Playlist.ResumeIndex ?? 0);
                return;
            }
            OnChanged();
        }

        public void Pause()
        {
            if (IsOpening)
            {
                playWhenOpened = !playWhenOpened;
                ShowFlash(playWhenOpened ? "열리면 재생함" : "열리면 멈춘 채로 둠", 2);
            }
            else Engine.Pause();
            OnChanged();
        }

        public void TogglePlayPause()
        {
            if (WantsPlaying) Pause(); else Play();
        }

        public void Stop()
        {
            CancelOpening();
            Engine.Stop();
            OnChanged();
        }

        /// 여는 중인 곡과, 실패한 뒤 곧 넘어갈 다음 곡을 취소함
        void CancelOpening()
        {
            resolveToken++;
            if (!IsOpening) return;
            IsOpening = false;
            timing = null;
            flashUntil = DateTime.MinValue;
        }

        /// 재생을 멈추고 목록을 비움
        public void ClearPlaylist()
        {
            CancelOpening();
            listToken++;
            Engine.Unload();
            Playlist.RemoveAll();
            OnChanged();
        }

        public void Next()
        {
            if (Playlist.NextIndex(shuffle, true) is int i) PlayIndex(i, kind: "다음");
        }

        public void Previous()
        {
            if (Playlist.PreviousIndex(shuffle, true) is int i) PlayIndex(i, kind: "이전");
        }

        /// 재생기의 이전·다음 버튼. 한 번 누르면 곡, 두 번 누르면 앨범을 넘기고 더 이어 누르면 앨범을 하나씩 더 넘김
        /// 첫 누름에서 곧바로 곡을 넘겨 반응이 늦지 않게 하고, 두 번째 누름이 오면 첫 누름 전 곡을 기준으로 앨범을 넘김
        /// 앨범이 하나뿐이면 넘길 앨범이 없으므로 누른 만큼 곡을 넘김
        Guid? trackBeforeClick;
        readonly ClickRun clicks = new ClickRun();

        public void TransportButton(string id)
        {
            bool isNext = id == "next";
            int count = clicks.Press(id, DateTime.UtcNow, System.Windows.Forms.SystemInformation.DoubleClickTime);
            if (count < 2 || Playlist.Albums.Count <= 1)
            {
                trackBeforeClick = Playlist.CurrentID;
                if (isNext) Next(); else Previous();
                return;
            }
            if (count == 2 && trackBeforeClick is Guid before && Playlist.IndexOf(before) != null) Playlist.CurrentID = before;
            if (isNext) NextAlbum(); else PreviousAlbum();
        }

        /// 다음 앨범의 첫 곡으로. 앨범은 폴더로 넣은 곡들이 붙어 있는 묶음
        public void NextAlbum()
        {
            if (!(Playlist.NextAlbumIndex(shuffle, true) is int i)) return;
            PlayIndex(i);
            if (CurrentTrack?.GroupName is string n) ShowFlash("앨범: " + n, 2);
        }

        public void PreviousAlbum()
        {
            if (!(Playlist.PreviousAlbumIndex(shuffle, true) is int i)) return;
            PlayIndex(i);
            if (CurrentTrack?.GroupName is string n) ShowFlash("앨범: " + n, 2);
        }

        void TrackFinished()
        {
            if (SleepAfterTrack)
            {
                CancelSleep();
                ShowFlash("취침 타이머: 곡이 끝나 멈춤", 3);
                Engine.Stop();
                OnChanged();
                return;
            }
            if (Playlist.NextIndex(shuffle, repeatOn) is int i) PlayIndex(i, kind: "자동");
            else
            {
                Engine.Stop();
                OnChanged();
            }
        }

        public void Seek(double t)
        {
            Engine.Seek(t);
            startedAt = CurrentTime;
            // 탐색하면 이어 붙인 다음 곡이 풀리므로 다시 붙일 수 있게 함
            gaplessNext = null;
            gaplessTriedID = null;
            PrepareGapless();
            OnChanged();
            NowPlaying.Shared.Refresh(true);
        }

        public void SeekBy(double delta)
        {
            if (!Engine.CanSeek) return;
            Seek(CurrentTime + delta);
        }

        /// 재생목록의 i번째 곡을 불러와 재생. position은 시작할 위치(초), kind는 시간 기록에 적을 까닭
        /// paused면 파일을 연 뒤 일시정지한 채로 둠
        public void PlayIndex(int i, bool autoplay = true, bool retried = false, double position = 0, string kind = "고름", bool paused = false)
        {
            if (i < 0 || i >= Playlist.Count) return;
            var track = Playlist.Tracks[i];
            // 사용자가 고른 곡이면 앞서 이어진 실패를 세지 않음
            if (kind != "자동" && kind != "다시") failureCount = 0;
            Playlist.CurrentIndex = i;
            StreamTitle = null;
            resolveToken++;
            int token = resolveToken;
            IsOpening = false;
            // 앞 곡을 닫지 않으면 여는 동안이나 실패한 뒤에 앞 곡이 이 곡의 제목으로 재생됨
            Engine.Close();
            TrackStarting(track);
            startedAt = position;

            if (eqAuto && track.IsFile && autoPresets.TryGetValue(track.Location, out EQPreset ap)) Apply(ap);

            if (track.Source == TrackSource.File && !MetadataLoader.FfmpegOnly.Contains(track.Extension))
            {
                try
                {
                    Engine.LoadFile(track.Location);
                    SetFileFormat(track.Location);
                    if (position > 0) Engine.Seek(position);
                    if (autoplay) Engine.Play();
                    else if (paused) Engine.OpenPaused();
                    OnChanged();
                    return;
                }
                catch
                {
                    // Windows가 못 여는 파일이면 ffmpeg로 다시 시도함
                    if (Tools.Find("ffmpeg") == null)
                    {
                        ShowFlash("열 수 없는 파일: " + track.LastComponent, 3);
                        SkipAfterFailure();
                        OnChanged();
                        return;
                    }
                }
            }

            var opening = track.Source == TrackSource.YouTube && autoplay
                ? new PlayTiming(kind, MediaResolver.CachedYouTube(track.Location) != null) : null;
            timing = opening;
            IsOpening = true;
            playWhenOpened = autoplay;
            OnChanged();
            UIThread.Background(() =>
            {
                MediaResolver.StreamInfo info = null;
                Exception error = null;
                try
                {
                    switch (track.Source)
                    {
                        case TrackSource.YouTube: info = MediaResolver.YouTubeStream(track.Location, opening); break;
                        case TrackSource.Radio: info = MediaResolver.Radio(track.Location); break;
                        default: info = MediaResolver.LocalFile(track.Location); break;
                    }
                }
                catch (Exception e) { error = e; }
                UIThread.Post(() =>
                {
                    if (token != resolveToken) return;
                    IsOpening = false;
                    // 여는 동안 목록에서 지웠으면 재생하지 않음
                    if (!(Playlist.IndexOf(track.Id) is int at))
                    {
                        OnChanged();
                        return;
                    }
                    if (info != null)
                    {
                        var t = Playlist.Tracks[at].Clone();  // 여는 동안 태그에서 읽은 제목과 가수를 잃지 않게 지금 것에서 이음
                        if (track.Source == TrackSource.YouTube && !track.IsChapter)
                        {
                            t.Title = t.Title ?? info.Title;
                            t.Artist = t.Artist ?? info.Artist;
                            // 0.5.4까지 저장한 목록에는 "가수 - 제목"이 제목으로 들어 있음
                            if (!string.IsNullOrEmpty(t.Artist) && t.Title != null && t.Title.StartsWith(t.Artist + " - ", StringComparison.Ordinal))
                                t.Title = t.Title.Substring(t.Artist.Length + 3);
                        }
                        if (track.Source == TrackSource.Radio && t.Title == null) t.Title = info.Title;
                        // 챕터는 끝 시각이 있으면 그 구간의 길이, 없으면 영상 끝까지
                        double? length = track.End != null ? track.Duration : info.Duration - track.Start;
                        t.Duration = length ?? t.Duration;
                        Playlist.Update(t);
                        if (info.Thumbnail is string thumb) LoadArtwork(() => Audio.Artwork.Download(thumb));
                        Engine.LoadStream(info.Url, info.SampleRate, info.Channels, length, track.Source == TrackSource.Radio,
                            track.Start, track.End != null);
                        SetFormat(info.BitrateKbps);
                        if (position > 0) Engine.Seek(position);
                        if (opening != null) opening.Opened = DateTime.UtcNow;
                        if (playWhenOpened) Engine.Play();
                    }
                    else
                    {
                        opening?.Failed("주소 조회");
                        bool offline = DownloadText.IsOffline(error.Message);
                        if (track.Source == TrackSource.YouTube && !retried && !offline)
                        {
                            // yt-dlp가 오래돼서 막혔을 수 있으므로 최신 버전을 받아 보고 한 번 더 시도함
                            IsOpening = true;
                            ShowFlash("yt-dlp 업데이트 확인 중…", 60);
                            ToolUpdater.CheckAfterFailure(updated =>
                            {
                                if (token != resolveToken) return;
                                IsOpening = false;
                                // 확인하는 동안 목록이 바뀌었을 수 있어 자리를 다시 찾음
                                if (!(Playlist.IndexOf(track.Id) is int now))
                                {
                                    OnChanged();
                                    return;
                                }
                                if (updated)
                                {
                                    ShowFlash("yt-dlp를 새 버전으로 바꿔 다시 시도함", 3);
                                    PlayIndex(now, playWhenOpened, true, position, "다시");
                                }
                                else
                                {
                                    ShowFlash(error.Message, 5);
                                    SkipAfterFailure();
                                }
                                OnChanged();
                            });
                            return;
                        }
                        // 인터넷이 끊겼으면 다음 곡도 열리지 않으므로 이 곡에서 멈춰 둠
                        ShowFlash(offline ? "인터넷에 연결할 수 없음" : error.Message, 5);
                        if (track.Source != TrackSource.Radio && !offline) SkipAfterFailure();
                    }
                    OnChanged();
                });
            });
        }

        /// 스트림이 열리지 않거나 도중에 끊김. 유튜브는 기억해 둔 주소가 만료됐을 수 있으므로 버리고 그 자리에서 한 번만 다시 엶
        void OpenFailed(string message, double position)
        {
            if (!(Playlist.CurrentIndex is int i))
            {
                OnChanged();
                return;
            }
            var track = Playlist.Tracks[i];
            timing?.Failed("연결");
            timing = null;
            if (track.Source == TrackSource.YouTube)
            {
                MediaResolver.ForgetYouTube(track.Location);
                if (reopenedID != track.Id)
                {
                    reopenedID = track.Id;
                    PlayIndex(i, position: position, kind: "다시");
                    return;
                }
                reopenedID = null;
            }
            ShowFlash(message, 5);
            if (track.Source != TrackSource.Radio) SkipAfterFailure();
        }

        /// 새 곡을 열 때마다: 앨범 아트, 가사, 음량 평준화 값, Last.fm 기록 준비
        void TrackStarting(Track track)
        {
            artworkToken++;
            Artwork = null;
            if (track.IsFile)
            {
                string path = track.Location;
                LoadArtwork(() => Audio.Artwork.ForFile(path));
            }
            Lyrics = null;
            replayGain = new ReplayGainValues();
            ApplyGain();
            extrasToken++;
            int token = extrasToken;
            if (track.IsFile)
            {
                string path = track.Location;
                UIThread.Background(() =>
                {
                    var info = TrackExtras.Load(path);
                    UIThread.Post(() =>
                    {
                        if (token != extrasToken) return;
                        Lyrics = info.Lyrics;
                        replayGain = info.ReplayGain;
                        ApplyGain();
                        OnChanged();
                    });
                });
            }
            gaplessNext = null;
            gaplessTriedID = null;
            listenID = track.Id;
            listenStart = DateTime.UtcNow;
            listened = 0;
            scrobbled = false;
            nowPlayingSent = false;
        }

        void ApplyGain() => Engine.SetGain(ReplayGain.Factor(replayGain, replayGainMode));

        void SetFileFormat(string path)
        {
            long size = 0;
            try { size = new FileInfo(path).Length; } catch { }
            SetFormat(Engine.Duration > 0 ? (int)(size * 8 / Engine.Duration / 1000) : 0);
        }

        // MARK: 갭리스

        /// 곡이 끝나기 10초 전에 다음 곡을 엔진에 이어 붙임
        void PrepareGapless()
        {
            var cur = CurrentTrack;
            if (cur?.End != null)
            {
                QueueNextChapter(cur);
                return;
            }
            var next = gapless && !SleepAfterTrack && Playlist.PeekNextIndex(shuffle, repeatOn) is int i && i != Playlist.CurrentIndex
                ? Playlist.Tracks[i] : null;
            // 처음부터 다시 재생하거나 출력 장치가 바뀌면 이어 붙인 곡이 풀리고, 셔플·반복·순서를 바꾸면 다음 곡이 달라짐
            if (gaplessNext != null && (!Engine.HasQueuedNext || gaplessNext != next?.Id && Engine.CancelQueued()))
            {
                gaplessNext = null;
                gaplessTriedID = null;
            }
            if (next == null || !IsPlaying || cur == null || cur.Source != TrackSource.File ||
                gaplessTriedID == cur.Id || Engine.Duration <= 0 || Engine.Duration - CurrentTime >= 10) return;
            gaplessTriedID = cur.Id;
            if (next.Source != TrackSource.File || MetadataLoader.FfmpegOnly.Contains(next.Extension) || !Engine.QueueNext(next.Location)) return;
            gaplessNext = next.Id;
        }

        /// 다음 곡이 같은 영상의 바로 다음 챕터이면 연결을 끊지 않고 이어 가게 함
        void QueueNextChapter(Track cur)
        {
            var next = !SleepAfterTrack && Playlist.PeekNextIndex(shuffle, repeatOn) is int i ? Playlist.Tracks[i] : null;
            // 끝을 모르는 챕터는 이어 붙이지 않고 새로 엶
            bool follows = next?.End != null && next.Duration != null && cur.ContinuesInto(next);
            if (Engine.QueueChapter(follows ? next.Start : (double?)null, follows ? next.Duration.Value : 0))
                gaplessNext = follows ? next.Id : (Guid?)null;
        }

        /// 이어 붙인 곡이 시작됨. 곡을 새로 열지 않고 표시만 바꿈
        void GaplessAdvanced()
        {
            if (SleepAfterTrack || gaplessNext == null || !(Playlist.PeekNextIndex(shuffle, repeatOn) is int i) || Playlist.Tracks[i].Id != gaplessNext)
            {
                // 취침 타이머가 "이 곡 끝나면"이거나 이어 붙인 뒤에 다음 곡이 달라졌으면 평소처럼 곡이 끝난 것으로 처리
                Engine.Stop();
                TrackFinished();
                return;
            }
            var track = Playlist.Tracks[i];
            startedAt = 0;
            Playlist.NextIndex(shuffle, repeatOn);  // 셔플의 마지막 곡이었으면 새 순서로 바꿈
            Playlist.CurrentIndex = i;
            StreamTitle = null;
            var sameVideo = track.IsChapter ? Artwork : null;
            TrackStarting(track);
            if (track.IsChapter)
            {
                Artwork = sameVideo;
                PrepareGapless();
            }
            else
            {
                if (eqAuto && autoPresets.TryGetValue(track.Location, out EQPreset p)) Apply(p);
                SetFileFormat(track.Location);
            }
            OnChanged();
        }

        // MARK: 유튜브 곡 준비

        /// 지금 곡이 나오는 동안 다음 유튜브 곡의 앞부분을 풀어 두어 곡 사이의 기다림을 줄임. 주소는 PrefetchAddress가 얻음
        /// 셔플·순서 바꾸기·삭제로 다음 곡이 바뀌면 다음 Tick에서 새 곡으로 바꿈
        void PrepareNextStream()
        {
            if (Engine.State == EngineState.Stopped && !IsResolving) Engine.DiscardPrepared();
            // 곡을 빠르게 넘기는 동안에는 연결하지 않음
            if (!IsPlaying || CurrentTime <= 2) return;
            var next = TrackAfterCurrent;
            var info = next != null && next.Source == TrackSource.YouTube && next.Id != Playlist.CurrentID
                ? MediaResolver.CachedYouTube(next.Location) : null;
            if (info == null)
            {
                Engine.DiscardPrepared();
                return;
            }
            if (info.AvailableAt is DateTime at && DateTime.UtcNow < at) return;
            if (!Engine.PrepareStream(info.Url, info.SampleRate, next.End != null ? next.Duration : info.Duration - next.Start, next.Start))
            {
                MediaResolver.ForgetYouTube(next.Location);
                prefetchFailed[next.Location] = DateTime.UtcNow;
            }
        }

        /// 「다음」 버튼은 반복을 꺼도 처음으로 돌아가므로 항상 반복으로 봄
        Track TrackAfterCurrent => Playlist.PeekNextIndex(shuffle, true) is int i ? Playlist.Tracks[i] : null;

        /// 목록에서 마우스를 올리거나 고른 곡. delay초 동안 그대로면 이 곡의 주소를 먼저 얻음
        public void HintTrack(int? i, double delay)
        {
            Guid? id = i is int k ? Playlist.Tracks[k].Id : (Guid?)null;
            if (id != hintID) hintFrom = DateTime.UtcNow.AddSeconds(delay);
            else if (delay == 0) hintFrom = DateTime.UtcNow;
            hintID = id;
        }

        /// 재생목록 유튜브 곡의 주소를 뒤에서 하나씩 얻어, 직접 고른 곡도 바로 열리게 함
        /// 유튜브가 막지 않게 사이를 두고 묻고, 세 번 잇달아 실패하면 30분 쉼
        void PrefetchAddress()
        {
            var now = DateTime.UtcNow;
            if (prefetching || IsResolving || now < prefetchPausedUntil) return;
            var track = PrefetchTarget(now);
            if (track == null) return;
            prefetching = true;
            string page = track.Location;
            UIThread.Background(() =>
            {
                try { MediaResolver.LookUpYouTube(page); } catch { }
                bool ok = MediaResolver.CachedYouTube(page) != null;
                PlayTiming.Log($"뒤에서 조회={PlayTiming.Seconds(now, DateTime.UtcNow)} {(ok ? "성공" : "실패")}");
                UIThread.Post(() =>
                {
                    prefetching = false;
                    prefetchedAt = DateTime.UtcNow;
                    if (ok)
                    {
                        prefetched.Add(page);
                        prefetchFailures = 0;
                        return;
                    }
                    prefetchFailed[page] = DateTime.UtcNow;
                    prefetchFailures++;
                    if (prefetchFailures >= 3)
                    {
                        prefetchFailures = 0;
                        prefetchPausedUntil = DateTime.UtcNow.AddMinutes(30);
                    }
                });
            });
        }

        /// 주소를 얻을 곡: 고르려는 곡 → 다음 곡 → 지금 곡에서 가까운 곡(앞뒤 50곡까지)
        Track PrefetchTarget(DateTime now)
        {
            if (now >= hintFrom && hintID is Guid id && Playlist.IndexOf(id) is int h && NeedsAddress(Playlist.Tracks[h], now))
                return Playlist.Tracks[h];
            if (IsPlaying && CurrentTime > 2 && TrackAfterCurrent is Track next && NeedsAddress(next, now)) return next;
            if ((now - prefetchedAt).TotalSeconds < 15) return null;
            int center = Playlist.CurrentIndex ?? 0;
            for (int distance = 0; distance <= 50; distance++)
            {
                foreach (int i in new[] { center + distance, center - distance })
                {
                    if (i >= 0 && i < Playlist.Count && NeedsAddress(Playlist.Tracks[i], now)) return Playlist.Tracks[i];
                }
            }
            return null;
        }

        /// 실패한 곡은 1시간 뒤에 다시 묻고, 재생하지 않는 동안에는 만료된 주소를 새로 얻지 않음
        bool NeedsAddress(Track t, DateTime now) =>
            t.Source == TrackSource.YouTube && MediaResolver.CachedYouTube(t.Location) == null &&
            (IsPlaying || !prefetched.Contains(t.Location)) &&
            !(prefetchFailed.TryGetValue(t.Location, out DateTime failed) && (now - failed).TotalHours <= 1);

        // MARK: 주기 작업

        /// 화면 타이머가 약 0.25초마다 부름
        public void Tick()
        {
            NoteHealthyPlayback();
            var now = DateTime.UtcNow;
            double dt = Math.Min(1, (now - lastTick).TotalSeconds);
            lastTick = now;
            PrepareGapless();
            PrepareNextStream();
            PrefetchAddress();
            TrackListening(dt);
            CheckSleep(now);
            if ((now - savedAt).TotalSeconds >= 5) SavePlaylist();
        }

        // MARK: Last.fm

        void TrackListening(double dt)
        {
            var t = CurrentTrack;
            if (!IsPlaying || t == null || t.Id != listenID || t.Source == TrackSource.Radio ||
                string.IsNullOrEmpty(t.Artist) || string.IsNullOrEmpty(t.Title)) return;
            if (!nowPlayingSent)
            {
                nowPlayingSent = true;
                LastFM.NowPlaying(t.Artist, t.Title, t.Album, Duration);
            }
            listened += dt;
            if (!scrobbled && Scrobble.ShouldScrobble(Duration, listened))
            {
                scrobbled = true;
                LastFM.Scrobble(t.Artist, t.Title, t.Album, Duration, listenStart);
            }
        }

        // MARK: 취침 타이머

        public void SetSleep(int? minutes)
        {
            CancelSleep();
            if (minutes is int m)
            {
                SleepAt = DateTime.UtcNow.AddMinutes(m);
                ShowFlash($"취침 타이머: {m}분 뒤 멈춤", 2);
            }
            OnChanged();
        }

        public void SetSleepAfterTrack()
        {
            CancelSleep();
            SleepAfterTrack = true;
            ShowFlash("취침 타이머: 이 곡이 끝나면 멈춤", 2);
            OnChanged();
        }

        public void CancelSleep()
        {
            SleepAt = null;
            SleepAfterTrack = false;
            fadeStart = null;
            Engine.SetFade(1);
        }

        /// 정한 시각이 되면 8초 동안 소리를 줄인 뒤 일시정지하고 볼륨을 되돌림
        void CheckSleep(DateTime now)
        {
            if (!(SleepAt is DateTime at) || now < at) return;
            if (!IsPlaying)
            {
                if (IsOpening)
                {
                    // 열린 뒤에 재생되지 않게 함
                    Stop();
                    ShowFlash("취침 타이머: 멈춤", 3);
                }
                CancelSleep();
                OnChanged();
                return;
            }
            if (fadeStart == null) fadeStart = now;
            double k = (now - fadeStart.Value).TotalSeconds / 8;
            if (k >= 1)
            {
                Engine.Pause();
                CancelSleep();
                ShowFlash("취침 타이머: 멈춤", 3);
                OnChanged();
            }
            else Engine.SetFade(1 - k);
        }

        void LoadArtwork(Func<Image> find)
        {
            int token = artworkToken;
            UIThread.Background(() =>
            {
                var image = find();
                UIThread.Post(() =>
                {
                    if (token != artworkToken || image == null) return;
                    Artwork = image;
                    OnChanged();
                });
            });
        }

        void SetFormat(int kbps)
        {
            Kbps = kbps;
            Khz = (int)Math.Round(Engine.SourceSampleRate / 1000);
            Channels = Engine.SourceChannels;
        }

        /// 열 수 없는 곡은 잠시 뒤 다음 곡으로 넘어감(목록 전체가 실패하면 멈춤)
        int failureCount;

        void SkipAfterFailure()
        {
            failureCount++;
            if (failureCount >= Playlist.Count) { failureCount = 0; return; }
            int token = resolveToken;
            var failed = Playlist.CurrentID;
            After(0.4, () =>
            {
                // 그사이 다른 곡을 골랐거나 정지를 눌렀으면 그대로 둠
                if (token != resolveToken) return;
                if (Playlist.NextIndex(shuffle, repeatOn) is int n && Playlist.Tracks[n].Id != failed) PlayIndex(n, kind: "자동");
                else failureCount = 0;
            });
        }

        /// 화면 스레드에서 잠시 뒤에 실행
        public static void After(double seconds, Action a)
        {
            var t = new System.Windows.Forms.Timer { Interval = Math.Max(1, (int)(seconds * 1000)) };
            t.Tick += (s, e) =>
            {
                t.Stop();
                t.Dispose();
                a();
            };
            t.Start();
        }

        /// 재생에 성공하면 실패 횟수를 지움. 이어서 연 곡은 시작 위치가 0이 아니므로 실제로 나아간 만큼을 봄
        public void NoteHealthyPlayback()
        {
            if (IsPlaying && CurrentTime > startedAt + 3)
            {
                failureCount = 0;
                reopenedID = null;
            }
        }

        // MARK: 재생목록에 넣기

        /// 넣는 순서를 지키면서 화면을 막지 않고 폴더를 훑는 줄
        Task listWork = Task.CompletedTask;

        /// replace면 목록을 바꾸고 첫 곡을 재생, 아니면 뒤에 붙임
        /// done은 목록에 넣은 뒤 불리고 넣은 곡 수를 받음. 유튜브 곡은 나중에 따로 들어가므로 세지 않음
        public void Add(IEnumerable<string> items, bool replace, int? index = null, Action<int> done = null)
        {
            var list = items.ToList();
            var youtube = list.Where(YouTube.IsYouTubeURL).ToList();
            var others = list.Where(u => !YouTube.IsYouTubeURL(u)).ToList();
            int token = listToken;
            readingLists++;
            listWork = listWork.ContinueWith(_ =>
            {
                var tracks = new List<Track>();
                try { tracks = MetadataLoader.Expand(others); }
                catch (Exception e) { ErrorLog.Write("목록 읽기", e); }
                UIThread.Post(() =>
                {
                    readingLists--;
                    if (token != listToken) tracks.Clear();  // 읽는 동안 목록을 비움
                    else
                    {
                        if (tracks.Count == 0 && others.Count > 0) ShowFlash("재생할 수 있는 파일이 없음", 3);
                        Insert(tracks, replace, index);
                        if (youtube.Count > 0) AddYouTube(youtube, replace && tracks.Count == 0);
                    }
                    done?.Invoke(tracks.Count);
                    OnChanged();
                });
            }, TaskScheduler.Default);
            OnChanged();
        }

        int insertCount;

        /// start는 넣은 곡 가운데 처음 재생할 위치
        void Insert(List<Track> tracks, bool replace, int? index, int start = 0)
        {
            if (tracks.Count == 0) return;
            insertCount++;
            if (replace)
            {
                Engine.Unload();
                Playlist.ReplaceAll(tracks);
            }
            else if (index is int at) Playlist.Insert(tracks, at);
            else
            {
                Playlist.Append(tracks);
                // 빈 목록에 넣었으면 재생을 누를 때 start부터 나오게 함
                if (start > 0 && Playlist.Count == tracks.Count) Playlist.CurrentIndex = start;
            }
            LoadMetadata(tracks);
            if (replace) PlayIndex(start);
            OnChanged();
        }

        public void AddYouTube(List<string> urls, bool replace)
        {
            int token = listToken;
            readingLists++;
            ShowFlash("유튜브 목록을 읽는 중…", 30);
            int before = insertCount;
            UIThread.Background(() =>
            {
                var all = new List<Track>();
                int start = 0;
                string notes = "";
                var failures = new List<string>();
                foreach (var u in urls)
                {
                    try
                    {
                        var r = MediaResolver.YouTubeEntries(u);
                        if (all.Count == 0) start = r.Start;
                        all.AddRange(r.Tracks);
                        notes += r.Note;
                    }
                    catch (Exception e) { failures.Add(e.Message); }
                }
                UIThread.Post(() =>
                {
                    readingLists--;
                    if (token != listToken)
                    {
                        OnChanged();
                        return;
                    }
                    if (failures.Count > 0)
                        ShowFlash(all.Count == 0 ? failures[0] : $"유튜브 {all.Count}곡 추가 · 주소 {failures.Count}개 실패: {failures[0]}", 8);
                    else ShowFlash($"유튜브 {all.Count}곡 추가" + notes, notes.Length > 0 ? 8 : 1.5);
                    // 읽는 동안 다른 곡이 들어왔으면 목록을 바꾸지 않고 이어 붙임(그 곡이 사라지지 않게)
                    Insert(all, replace && insertCount == before, null, start);
                    OnChanged();
                });
            });
        }

        public void AddRadio(string url, string name, bool replace)
        {
            Insert(new List<Track> { new Track(url, name) }, replace, null);
        }

        void LoadMetadata(List<Track> tracks)
        {
            var files = tracks.Where(t => t.IsFile).ToList();
            if (files.Count == 0) return;
            UIThread.Background(() =>
            {
                var batch = new List<Track>();
                void Flush()
                {
                    var b = batch;
                    batch = new List<Track>();
                    UIThread.Post(() =>
                    {
                        foreach (var t in b) Playlist.Update(t);
                        OnChanged();
                    });
                }
                foreach (var t in files)
                {
                    try { batch.Add(MetadataLoader.Load(t)); }
                    catch (Exception e) { ErrorLog.Write("곡 정보", e); }  // 한 곡 때문에 나머지를 못 읽지 않게
                    if (batch.Count >= 25) Flush();
                }
                Flush();
            });
        }

        public void RefreshMetadata(Track track)
        {
            Playlist.Update(MetadataLoader.Load(track));
            OnChanged();
        }

        // MARK: 저장·복원

        static string SavedPlaylistPath => Path.Combine(Settings.Directory, "마지막 재생목록.m3u8");

        public void Restore()
        {
            volume = Settings.GetDouble("volume", 1);
            Engine.SetVolume(volume);
            balance = Settings.GetDouble("balance");
            Engine.SetBalance(balance);
            if (Settings.GetDoubles("eqBands") is double[] b && b.Length == 10) eqBands = b;
            preamp = Settings.GetDouble("preamp");
            eqOn = Settings.GetBool("eqOn", true);
            eqHeadroom = Settings.GetBool("eqHeadroom", true);
            eqAuto = Settings.GetBool("eqAuto");
            shuffle = Settings.GetBool("shuffle");
            if (shuffle) Playlist.ResetShuffle();
            repeatOn = Settings.GetBool("repeat");
            visMode = VisModes.FromKey(Settings.GetString("visMode") ?? "spectrum");
            showRemaining = Settings.GetBool("showRemaining");
            scrollTitle = Settings.GetBool("scrollTitle", true);
            visPeaks = Settings.GetBool("visPeaks", true);
            visFalloff = Settings.GetDouble("visFalloff", 0.6);
            matchDeviceRate = Settings.GetBool("matchDeviceRate", true);
            Engine.MatchDeviceRate = matchDeviceRate;
            gapless = Settings.GetBool("gapless", true);
            replayGainMode = ReplayGain.FromKey(Settings.GetString("replayGain") ?? "") ?? ReplayGainMode.Off;
            exclusive = Settings.GetBool("exclusive");
            Engine.Exclusive = exclusive;
            if (Settings.Get("userPresets") is IEnumerable up && !(up is string))
                userPresets = up.OfType<IDictionary<string, object>>().Select(EQPreset.FromDict).Where(p => p != null).ToList();
            if (Settings.Get("autoPresets") is IDictionary<string, object> ad)
            {
                autoPresets = new Dictionary<string, EQPreset>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in ad)
                    if (kv.Value is IDictionary<string, object> d && EQPreset.FromDict(d) is EQPreset p) autoPresets[kv.Key] = p;
            }
            theme = ThemeStore.Theme(Settings.GetString("theme")) ?? Theme.Base291;

            RestorePlaylist();
            ApplyEQ();
            ApplyGain();
            OnChanged();
        }

        void RestorePlaylist()
        {
            string path = SavedPlaylistPath;
            var tracks = KeptFile.Read(path, b =>
            {
                string text = TextDecoding.DecodeFile(b);
                return text.StartsWith("#EXTM3U") ? PlaylistFile.Parse(text, Settings.Directory, PlaylistFormat.M3u) : null;
            });
            if (tracks == null)
            {
                if (File.Exists(path)) ShowFlash($"마지막 재생목록을 읽지 못함. {Path.GetFileName(path)}.broken으로 남겨 둠", 10);
                return;
            }
            Playlist.ReplaceAll(tracks);
            LoadMetadata(tracks);
            int i = Settings.GetInt("currentIndex");
            if (i >= 0 && i < Playlist.Count) Playlist.CurrentIndex = i;
        }

        string savedPlaylist;
        DateTime savedAt = DateTime.UtcNow;
        bool saveFailed;

        /// 바뀐 재생목록과 현재 곡을 저장함. 앱이 갑자기 꺼져도 남게 5초마다 부름
        void SavePlaylist()
        {
            savedAt = DateTime.UtcNow;
            string text = PlaylistFile.Serialize(Playlist.Tracks, PlaylistFormat.M3u);
            if (text != savedPlaylist)
            {
                try
                {
                    KeptFile.Write(SavedPlaylistPath, new UTF8Encoding(false).GetBytes(text));
                    savedPlaylist = text;
                    saveFailed = false;
                }
                catch (Exception e)
                {
                    if (!saveFailed) ShowFlash("재생목록을 저장하지 못함: " + e.Message, 5);
                    saveFailed = true;
                }
            }
            int i = Playlist.CurrentIndex ?? Playlist.ResumeIndex ?? 0;
            if (Settings.GetInt("currentIndex") != i) Settings.Set("currentIndex", i);
        }

        public void Save()
        {
            SavePlaylist();
            Settings.Set("theme", theme.Name);
        }

        public void SetTheme(Theme t)
        {
            Theme = t;
            Settings.Set("theme", t.Name);
        }
    }
}
