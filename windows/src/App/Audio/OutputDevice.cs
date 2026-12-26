using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using SoriAmp.Interop;

namespace SoriAmp.Audio
{
    /// 출력 장치 고르기, 공유 모드 샘플레이트 조절, 독점 모드
    /// 장치 샘플레이트를 곡과 같게 맞추면 Windows 오디오 엔진이 중간에서 리샘플링하지 않아 원음이 그대로 나감
    static class OutputDevice
    {
        public struct Info
        {
            public string Id;
            public string Name;
        }

        /// 고른 장치의 ID. null이면 시스템 기본 출력을 따라감
        public static string SelectedId
        {
            get => Settings.GetString("outputDeviceUID");
            set
            {
                Settings.Set("outputDeviceUID", value);
                Settings.Set("outputDeviceName", value == null ? null : NameOf(value));
            }
        }

        /// 고른 장치가 빠져 있으면 그 이름. 아니면 null
        public static string MissingName => SelectedId is string id && !All.Any(d => d.Id == id)
            ? Settings.GetString("outputDeviceName") ?? "고른 장치" : null;

        static IMMDeviceEnumerator NewEnumerator() => (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();

        /// 쓸 수 있는 출력 장치 목록
        public static List<Info> All
        {
            get
            {
                var list = new List<Info>();
                try
                {
                    var en = NewEnumerator();
                    if (en.EnumAudioEndpoints(EDataFlow.Render, DeviceState.Active, out IMMDeviceCollection col) != 0) return list;
                    col.GetCount(out int n);
                    for (int i = 0; i < n; i++)
                    {
                        if (col.Item(i, out IMMDevice d) != 0) continue;
                        d.GetId(out string id);
                        list.Add(new Info { Id = id, Name = FriendlyName(d) ?? id });
                        Marshal.ReleaseComObject(d);
                    }
                    Marshal.ReleaseComObject(col);
                    Marshal.ReleaseComObject(en);
                }
                catch { }
                return list;
            }
        }

        static string FriendlyName(IMMDevice d)
        {
            if (d.OpenPropertyStore(0, out IPropertyStore ps) != 0) return null;
            var key = PKey.DeviceFriendlyName;
            string name = null;
            if (ps.GetValue(ref key, out PropVariant v) == 0)
            {
                name = v.AsString();
                PropVariant.PropVariantClear(ref v);
            }
            Marshal.ReleaseComObject(ps);
            return name;
        }

        public static string DefaultId
        {
            get
            {
                try
                {
                    var en = NewEnumerator();
                    if (en.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Multimedia, out IMMDevice d) != 0) return null;
                    d.GetId(out string id);
                    Marshal.ReleaseComObject(d);
                    Marshal.ReleaseComObject(en);
                    return id;
                }
                catch { return null; }
            }
        }

        /// 실제로 소리를 낼 장치. 고른 장치가 빠져 있으면 시스템 기본 출력
        /// 독점 중에는 그 장치를 계속 씀. 독점하면서 다른 앱용 기본 출력을 딴 장치로 옮기므로,
        /// 그 변경을 따라가면 독점한 장치를 놓고 새 장치를 독점하는 일이 되풀이됨
        public static string Target
        {
            get
            {
                var all = All;
                string sel = SelectedId;
                if (sel != null && all.Any(d => d.Id == sel)) return sel;
                if (HoggedId != null && all.Any(d => d.Id == HoggedId)) return HoggedId;
                return DefaultId;
            }
        }

        public static string NameOf(string id) => All.FirstOrDefault(d => d.Id == id).Name;

        public static string DeviceName
        {
            get
            {
                string t = Target;
                return t == null ? "알 수 없음" : (NameOf(t) ?? "알 수 없음");
            }
        }

        // MARK: 공유 모드 형식(샘플레이트)

        static IPolicyConfig Policy()
        {
            try { return (IPolicyConfig)new PolicyConfigComObject(); } catch { return null; }
        }

        /// 공유 모드에서 Windows가 장치를 돌리는 샘플레이트
        public static int CurrentRate => Target is string t ? RateOf(t) : 0;

        public static int RateOf(string id)
        {
            var pc = Policy();
            if (pc == null) return 0;
            try
            {
                if (pc.GetDeviceFormat(id, 0, out IntPtr f) != 0 || f == IntPtr.Zero) return 0;
                int r = WaveFormat.Read(f).SampleRate;
                Marshal.FreeCoTaskMem(f);
                return r;
            }
            finally { Marshal.ReleaseComObject(pc); }
        }

        /// 앱이 처음 바꾸기 전의 형식. 종료할 때 되돌림
        static byte[] originalFormat;
        static string originalDevice;

        // 앱이 갑자기 꺼져도 다음에 켤 때 되돌릴 수 있게 바꾸기 전의 값을 설정에도 적어 둠
        const string FormatKey = "output.original", DefaultsKey = "output.defaults";

        /// 앞서 갑자기 꺼져 되돌리지 못한 장치 형식과 기본 출력을 되돌림. 앱을 켤 때 한 번 부름
        public static void Recover()
        {
            if (Settings.GetStrings(FormatKey) is string[] f && f.Length == 2)
            {
                originalDevice = f[0];
                originalFormat = Convert.FromBase64String(f[1]);
                RestoreOriginal();
            }
            if (Settings.GetStrings(DefaultsKey) is string[] d && d.Length == 3)
            {
                defaultsBeforeHog = d.Select(id => id.Length > 0 ? id : null).ToArray();
                ReleaseHog();
            }
        }

        /// 장치가 그 샘플레이트를 하드웨어로 지원하는지. 독점 모드 형식 확인으로 알아봄
        public static bool Supports(string id, int rate)
        {
            return ExclusiveFormat(id, rate, 2) != null;
        }

        /// 이 장치가 독점 모드에서 받아 주는 형식. 정밀도가 높은 것부터 시도함
        public static WaveFormat.Info? ExclusiveFormat(string id, int rate, int channels)
        {
            IAudioClient client = Activate(id);
            if (client == null) return null;
            try
            {
                var tries = new[]
                {
                    (32, 32, true), (32, 24, false), (32, 32, false), (24, 24, false), (16, 16, false),
                };
                foreach (var (container, valid, isFloat) in tries)
                {
                    var f = new WaveFormat.Info { SampleRate = rate, Channels = channels, ContainerBits = container, ValidBits = valid, IsFloat = isFloat };
                    IntPtr p = WaveFormat.Alloc(f);
                    try
                    {
                        if (client.IsFormatSupported(AudClnt.ShareModeExclusive, p, out IntPtr closest) == 0) return f;
                        if (closest != IntPtr.Zero) Marshal.FreeCoTaskMem(closest);
                    }
                    finally { Marshal.FreeCoTaskMem(p); }
                }
                return null;
            }
            finally { Marshal.ReleaseComObject(client); }
        }

        public static IAudioClient Activate(string id)
        {
            try
            {
                var en = NewEnumerator();
                try
                {
                    if (en.GetDevice(id, out IMMDevice d) != 0) return null;
                    Guid iid = AudioIids.IAudioClient;
                    int hr = d.Activate(ref iid, AudioIids.ClsCtxAll, IntPtr.Zero, out object o);
                    Marshal.ReleaseComObject(d);
                    return hr == 0 ? (IAudioClient)o : null;
                }
                finally { Marshal.ReleaseComObject(en); }
            }
            catch { return null; }
        }

        /// 장치가 지원하는 값일 때만 바꿈. 바꿨거나 이미 같으면 true
        public static bool SetRate(string id, int rate)
        {
            if (id == null || rate <= 0) return false;
            var pc = Policy();
            if (pc == null) return false;
            try
            {
                if (pc.GetDeviceFormat(id, 0, out IntPtr cur) != 0 || cur == IntPtr.Zero) return false;
                var curInfo = WaveFormat.Read(cur);
                byte[] curBytes = WaveFormat.Copy(cur);
                Marshal.FreeCoTaskMem(cur);
                if (curInfo.SampleRate == rate) return true;
                if (!Supports(id, rate)) return false;
                if (originalDevice != id)
                {
                    // 다른 장치로 옮겼으면 앞 장치부터 원래대로 돌려놓음
                    RestoreOriginal();
                    originalFormat = curBytes;
                    originalDevice = id;
                    Settings.Set(FormatKey, new[] { id, Convert.ToBase64String(curBytes) });
                }
                // 비트 깊이·채널은 그대로 두고 샘플레이트만 바꿈
                var want = curInfo;
                want.SampleRate = rate;
                IntPtr p = WaveFormat.Alloc(want);
                try
                {
                    return pc.SetDeviceFormat(id, p, p) == 0 && RateOf(id) == rate;
                }
                finally { Marshal.FreeCoTaskMem(p); }
            }
            catch { return false; }
            finally { Marshal.ReleaseComObject(pc); }
        }

        /// 앱이 바꿔 둔 장치 형식을 원래대로 돌려놓음. 장치가 빠졌으면 아무것도 하지 않음
        public static void RestoreOriginal()
        {
            byte[] f = originalFormat;
            string id = originalDevice;
            originalFormat = null;
            originalDevice = null;
            if (f == null || id == null || !All.Any(d => d.Id == id)) return;
            Settings.Remove(FormatKey);
            var pc = Policy();
            if (pc == null) return;
            IntPtr p = WaveFormat.FromBytes(f);
            try { pc.SetDeviceFormat(id, p, p); }
            catch { }
            finally
            {
                Marshal.FreeCoTaskMem(p);
                Marshal.ReleaseComObject(pc);
            }
        }

        // MARK: 독점 모드

        /// 앱이 독점하고 있는 장치(다른 앱 소리가 섞이지 않음)
        public static string HoggedId { get; private set; }

        /// 독점하는 동안 다른 앱 소리가 막히지 않게, 그 장치가 기본 출력이면 기본 출력을 다른 장치로 옮겨 둠
        /// 원래 기본 출력은 독점을 풀거나 앱을 끝낼 때 돌려놓음
        static string[] defaultsBeforeHog;

        public static void Hog(string id)
        {
            if (HoggedId == id) return;
            ReleaseHog();
            HoggedId = id;
            var roles = new[] { ERole.Console, ERole.Multimedia, ERole.Communications };
            var en = NewEnumerator();
            var before = roles.Select(r =>
            {
                if (en.GetDefaultAudioEndpoint(EDataFlow.Render, r, out IMMDevice d) != 0) return null;
                d.GetId(out string did);
                Marshal.ReleaseComObject(d);
                return did;
            }).ToArray();
            Marshal.ReleaseComObject(en);
            if (!before.Contains(id)) return;
            string other = All.Select(d => d.Id).FirstOrDefault(d => d != id);
            if (other == null) return;
            defaultsBeforeHog = before;
            Settings.Set(DefaultsKey, before.Select(d => d ?? "").ToArray());
            var pc = Policy();
            if (pc == null) return;
            for (int i = 0; i < roles.Length; i++)
                if (before[i] == id) pc.SetDefaultEndpoint(other, roles[i]);
            Marshal.ReleaseComObject(pc);
        }

        /// 독점을 풀고 옮겨 둔 기본 출력을 원래 장치로 돌려놓음. 종료할 때도 부름
        public static void ReleaseHog()
        {
            HoggedId = null;
            var before = defaultsBeforeHog;
            defaultsBeforeHog = null;
            if (before == null) return;
            Settings.Remove(DefaultsKey);
            var present = new HashSet<string>(All.Select(d => d.Id));
            var pc = Policy();
            if (pc == null) return;
            var roles = new[] { ERole.Console, ERole.Multimedia, ERole.Communications };
            for (int i = 0; i < roles.Length; i++)
                if (before[i] != null && present.Contains(before[i])) pc.SetDefaultEndpoint(before[i], roles[i]);
            Marshal.ReleaseComObject(pc);
        }
    }

    /// 시스템 기본 출력이 바뀌거나 장치가 빠지고 들어올 때 알려 줌. 다른 스레드에서 불림
    sealed class DeviceWatcher : IMMNotificationClient
    {
        readonly Action changed;
        IMMDeviceEnumerator en;

        public DeviceWatcher(Action changed)
        {
            this.changed = changed;
            en = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            en.RegisterEndpointNotificationCallback(this);
        }

        public void OnDeviceStateChanged(string id, int state) => changed();
        public void OnDeviceAdded(string id) { }
        public void OnDeviceRemoved(string id) => changed();

        public void OnDefaultDeviceChanged(EDataFlow flow, ERole role, string id)
        {
            if (flow == EDataFlow.Render && role == ERole.Multimedia) changed();
        }

        public void OnPropertyValueChanged(string id, PropertyKey key) { }
    }
}
