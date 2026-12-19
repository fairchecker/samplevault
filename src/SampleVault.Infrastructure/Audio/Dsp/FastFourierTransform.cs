namespace SampleVault.Infrastructure.Audio.Dsp;

/// <summary>
/// Iterative in-place Radix-2 Cooley-Tukey Fast Fourier Transform and windowing utilities.
/// </summary>
public static class FastFourierTransform
{
    public static double[] CreateHannWindow(int size)
    {
        var window = new double[size];
        var factor = 2.0 * Math.PI / (size - 1);
        for (var i = 0; i < size; i++)
        {
            window[i] = 0.5 * (1.0 - Math.Cos(factor * i));
        }

        return window;
    }

    public static void Forward(double[] real, double[] imag)
    {
        var n = real.Length;
        if (n <= 1 || (n & (n - 1)) != 0)
        {
            throw new ArgumentException("FFT length must be a power of two greater than 1.", nameof(real));
        }

        // Bit-reversal permutation
        var j = 0;
        for (var i = 0; i < n; i++)
        {
            if (i < j)
            {
                (real[i], real[j]) = (real[j], real[i]);
                (imag[i], imag[j]) = (imag[j], imag[i]);
            }

            var bit = n >> 1;
            while (bit > 0 && (j & bit) != 0)
            {
                j ^= bit;
                bit >>= 1;
            }

            j |= bit;
        }

        // Cooley-Tukey butterflies
        for (var len = 2; len <= n; len <<= 1)
        {
            var halfLen = len >> 1;
            var angle = -2.0 * Math.PI / len;
            var wStepReal = Math.Cos(angle);
            var wStepImag = Math.Sin(angle);

            for (var start = 0; start < n; start += len)
            {
                var wReal = 1.0;
                var wImag = 0.0;

                for (var k = 0; k < halfLen; k++)
                {
                    var uIdx = start + k;
                    var vIdx = uIdx + halfLen;

                    var tReal = wReal * real[vIdx] - wImag * imag[vIdx];
                    var tImag = wReal * imag[vIdx] + wImag * real[vIdx];

                    real[vIdx] = real[uIdx] - tReal;
                    imag[vIdx] = imag[uIdx] - tImag;
                    real[uIdx] += tReal;
                    imag[uIdx] += tImag;

                    var nextWReal = wReal * wStepReal - wImag * wStepImag;
                    wImag = wReal * wStepImag + wImag * wStepReal;
                    wReal = nextWReal;
                }
            }
        }
    }
}
