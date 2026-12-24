namespace Daytrip;

/// <summary>
/// 让音乐从远处飘过来：开头又闷又小声、回声很长，像隔着雪；慢慢走近，变清楚以后就一直清楚。
/// </summary>
internal sealed class Haze(int rate)
{
    private const float ApproachSeconds = 40, FadeInSeconds = 6;
    private const float FarHz = 600, NearHz = 20000;                // 远处和近处各保留到多高的频率
    private const float FarLevel = 0.35f;                           // 远处的音量是近处的几成
    private const float FarDry = 0.45f, FarWet = 0.9f, NearWet = 0.08f;
    private const float FarSpread = 0.5f;                           // 远处左右声道靠拢
    private const float Decay = 0.87f, Damping = 0.45f;

    private static readonly float[] EchoSeconds = [0.0297f, 0.0371f, 0.0411f, 0.0437f], SmearSeconds = [0.0050f, 0.0017f];

    private readonly Side _left = new(rate, 1), _right = new(rate, 1.031f);
    private long _frame;

    /// <summary>就地处理，左右声道交错排列。</summary>
    public void Process(Span<float> samples, float level)
    {
        float cut = 0, gain = 0, dry = 0, wet = 0, spread = 0;
        for (var i = 0; i + 1 < samples.Length; i += 2, _frame++)
        {
            if (i % 128 == 0)
            {
                var t = _frame / (float)rate;
                var near = MathF.Min(1, t / ApproachSeconds);
                near = near * near * (3 - 2 * near);
                cut = 1 - MathF.Exp(-MathF.Tau * FarHz * MathF.Pow(NearHz / FarHz, near) / rate);
                gain = level * float.Lerp(FarLevel, 1, near) * MathF.Min(1, t / FadeInSeconds);
                dry = float.Lerp(FarDry, 1, near);
                wet = float.Lerp(FarWet, NearWet, near);
                spread = float.Lerp(FarSpread, 1, near);
            }
            var middle = (samples[i] + samples[i + 1]) / 2;
            var side = (samples[i] - samples[i + 1]) / 2 * spread;
            samples[i] = MathF.Tanh(_left.Next(middle + side, cut, dry, wet) * gain);
            samples[i + 1] = MathF.Tanh(_right.Next(middle - side, cut, dry, wet) * gain);
        }
    }

    private sealed class Side(int rate, float stretch)
    {
        private readonly float[][] _echo = [.. EchoSeconds.Select(s => new float[(int)(s * stretch * rate)])];
        private readonly float[][] _smear = [.. SmearSeconds.Select(s => new float[(int)(s * stretch * rate)])];
        private readonly int[] _echoAt = new int[EchoSeconds.Length], _smearAt = new int[SmearSeconds.Length];
        private readonly float[] _dull = new float[EchoSeconds.Length];
        private float _first, _second;

        public float Next(float x, float cut, float dry, float wet)
        {
            _first += cut * (x - _first);
            _second += cut * (_first - _second);
            var tail = 0f;
            for (var i = 0; i < _echo.Length; i++)
            {
                ref var slot = ref _echo[i][_echoAt[i]];
                tail += slot;
                _dull[i] += (1 - Damping) * (slot - _dull[i]);
                slot = _second + _dull[i] * Decay;
                _echoAt[i] = (_echoAt[i] + 1) % _echo[i].Length;
            }
            tail /= _echo.Length;
            for (var i = 0; i < _smear.Length; i++)
            {
                ref var slot = ref _smear[i][_smearAt[i]];
                var late = slot;
                slot = tail + late * 0.5f;
                tail = late - slot * 0.5f;
                _smearAt[i] = (_smearAt[i] + 1) % _smear[i].Length;
            }
            return _second * dry + tail * wet;
        }
    }
}
