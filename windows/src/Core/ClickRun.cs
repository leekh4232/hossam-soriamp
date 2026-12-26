using System;

namespace SoriAmp.Core
{
    // 같은 단추를 잇달아 누른 횟수
    public sealed class ClickRun
    {
        string last;
        DateTime at;
        int count;

        // 이번 누름이 몇 번째인지. 앞 누름에서 withinMs가 지났거나 다른 단추면 1
        public int Press(string id, DateTime now, double withinMs)
        {
            count = id == last && (now - at).TotalMilliseconds <= withinMs ? count + 1 : 1;
            last = id;
            at = now;
            return count;
        }
    }
}
