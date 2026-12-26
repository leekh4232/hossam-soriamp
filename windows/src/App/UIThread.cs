using System;
using System.Threading;

namespace SoriAmp
{
    /// 백그라운드 스레드에서 화면 스레드로 일을 넘김
    static class UIThread
    {
        static SynchronizationContext context;

        /// 화면 스레드에서 한 번 부름(창을 만든 뒤)
        public static void Init() => context = SynchronizationContext.Current;

        /// 화면 스레드에서 돌리고 결과를 기다림. 화면 스레드에서 부르면 바로 돌림
        public static T Invoke<T>(Func<T> f)
        {
            var c = context;
            if (c == null || SynchronizationContext.Current == c) return f();
            T value = default(T);
            Exception error = null;
            c.Send(_ =>
            {
                try { value = f(); }
                catch (Exception e) { error = e; }
            }, null);
            if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
            return value;
        }

        /// 뒤에서 돌림. 처리하지 못한 예외로 앱이 꺼지지 않게 기록만 남김
        public static void Background(Action a) => ThreadPool.QueueUserWorkItem(_ =>
        {
            try { a(); }
            catch (Exception e) { ErrorLog.Write("뒤에서 하는 일", e); }
        });

        public static void Post(Action a)
        {
            var c = context;
            if (c == null) { a(); return; }
            try
            {
                c.Post(_ =>
                {
                    try { a(); }
                    catch (Exception e) { ErrorLog.Write("화면", e); }
                }, null);
            }
            catch (InvalidOperationException) { }  // 앱이 끝나는 중이라 화면 스레드가 이미 없음
        }
    }
}
