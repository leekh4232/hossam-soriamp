using System;
using System.Runtime.InteropServices;
using System.Threading;
using SoriAmp.Core;
using Windows.Media;
using Windows.Storage.Streams;

namespace SoriAmp
{
    [ComImport, Guid("ddb0472d-c911-4a1f-86d9-dc3d71a95f5a"), InterfaceType(ComInterfaceType.InterfaceIsIInspectable)]
    interface ISystemMediaTransportControlsInterop
    {
        [return: MarshalAs(UnmanagedType.IInspectable)]
        object GetForWindow(IntPtr hwnd, [In] ref Guid riid);
    }

    /// 키보드 재생 키, 블루투스 이어폰 버튼, Windows 볼륨 팝업의 미디어 정보(SMTC)와 연결
    sealed class NowPlaying
    {
        public static readonly NowPlaying Shared = new NowPlaying();

        [DllImport("combase.dll", PreserveSig = false)]
        static extern void RoGetActivationFactory([MarshalAs(UnmanagedType.HString)] string id, [In] ref Guid iid,
            [MarshalAs(UnmanagedType.IInspectable)] out object factory);

        SystemMediaTransportControls smtc;
        string lastSignature = "";
        object lastArt;

        /// 메인 창을 만든 뒤 화면 스레드에서 한 번 부름
        public void Setup(IntPtr hwnd)
        {
            try
            {
                var iid = typeof(ISystemMediaTransportControlsInterop).GUID;
                RoGetActivationFactory("Windows.Media.SystemMediaTransportControls", ref iid, out object factory);
                var smtcIid = new Guid("99FA3FF4-1742-42A6-902E-087D41F965EC");
                smtc = (SystemMediaTransportControls)((ISystemMediaTransportControlsInterop)factory).GetForWindow(hwnd, ref smtcIid);
                smtc.IsEnabled = true;
                smtc.IsPlayEnabled = true;
                smtc.IsPauseEnabled = true;
                smtc.IsStopEnabled = true;
                smtc.IsNextEnabled = true;
                smtc.IsPreviousEnabled = true;
                smtc.ButtonPressed += (s, e) => UIThread.Post(() => Pressed(e.Button));
                smtc.PlaybackPositionChangeRequested += (s, e) =>
                {
                    double t = e.RequestedPlaybackPosition.TotalSeconds;
                    UIThread.Post(() => { if (PlayerController.Shared.Engine.CanSeek) PlayerController.Shared.Seek(t); });
                };
            }
            catch
            {
                smtc = null;  // 미디어 정보를 못 쓰는 Windows에서도 재생은 함
            }
            Refresh(true);
        }

        static void Pressed(SystemMediaTransportControlsButton b)
        {
            var c = PlayerController.Shared;
            switch (b)
            {
                case SystemMediaTransportControlsButton.Play: if (!c.WantsPlaying) c.Play(); break;
                case SystemMediaTransportControlsButton.Pause: if (c.WantsPlaying) c.Pause(); break;
                case SystemMediaTransportControlsButton.Stop: c.Stop(); break;
                case SystemMediaTransportControlsButton.Next: c.Next(); break;
                case SystemMediaTransportControlsButton.Previous: c.Previous(); break;
            }
        }

        /// 상태가 바뀌었을 때만 알림. 볼륨을 움직일 때처럼 자주 불려도 같은 내용이면 건너뜀
        /// force는 탐색처럼 재생 위치만 바뀐 경우에 씀
        public void Refresh(bool force = false)
        {
            if (smtc == null) return;
            var c = PlayerController.Shared;
            var t = c.CurrentTrack;
            try
            {
                if (t == null || !(c.Engine.HasSource || c.IsOpening))
                {
                    if (lastSignature != "none")
                    {
                        smtc.DisplayUpdater.ClearAll();
                        smtc.DisplayUpdater.Update();
                        smtc.PlaybackStatus = MediaPlaybackStatus.Closed;
                        lastSignature = "none";
                    }
                    return;
                }
                string title = t.Source == TrackSource.Radio ? (c.StreamTitle ?? t.DisplayTitle) : (t.Title ?? t.FileName);
                var state = c.WantsPlaying ? MediaPlaybackStatus.Playing : c.IsPaused ? MediaPlaybackStatus.Paused : MediaPlaybackStatus.Stopped;
                string sig = $"{t.Id}|{title}|{t.Artist}|{state}|{c.Duration}|{c.Artwork?.GetHashCode()}";
                if (!force && sig == lastSignature) return;
                lastSignature = sig;

                var u = smtc.DisplayUpdater;
                u.Type = MediaPlaybackType.Music;
                u.MusicProperties.Title = title ?? "";
                u.MusicProperties.Artist = t.Source == TrackSource.Radio ? t.DisplayTitle : (t.Artist ?? "");
                u.MusicProperties.AlbumTitle = t.Album ?? "";
                if (!ReferenceEquals(lastArt, c.Artwork))
                {
                    lastArt = c.Artwork;
                    u.Thumbnail = c.Artwork != null ? Thumbnail(Audio.Artwork.Png(c.Artwork)) : null;
                }
                u.Update();
                smtc.PlaybackStatus = state;

                var tl = new SystemMediaTransportControlsTimelineProperties
                {
                    StartTime = TimeSpan.Zero,
                    MinSeekTime = TimeSpan.Zero,
                    Position = TimeSpan.FromSeconds(c.CurrentTime),
                    MaxSeekTime = TimeSpan.FromSeconds(c.Engine.CanSeek ? c.Duration : 0),
                    EndTime = TimeSpan.FromSeconds(Math.Max(0, c.Duration)),
                };
                smtc.UpdateTimelineProperties(tl);
            }
            catch { }
        }

        static RandomAccessStreamReference Thumbnail(byte[] png)
        {
            var ms = new InMemoryRandomAccessStream();
            var w = new DataWriter(ms);
            w.WriteBytes(png);
            var op = w.StoreAsync();
            // await를 쓰려면 Windows 전체 메타데이터가 필요해서 짧게 기다림
            for (int i = 0; i < 400 && op.Status == Windows.Foundation.AsyncStatus.Started; i++) Thread.Sleep(5);
            w.DetachStream();
            ms.Seek(0);
            return RandomAccessStreamReference.CreateFromStream(ms);
        }
    }
}
