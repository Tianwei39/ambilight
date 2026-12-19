namespace AmbilightControl.Services;

/// <summary>迭代式 radix-2 复数 FFT（原地计算，长度必须是 2 的幂）。</summary>
public static class Fft
{
    public static void Transform(double[] real, double[] imaginary)
    {
        int length = real.Length;
        if (length != imaginary.Length || length == 0 || (length & (length - 1)) != 0)
        {
            throw new ArgumentException("FFT 长度必须为非零 2 的幂");
        }

        // 位反转置换。
        for (int i = 1, j = 0; i < length; i++)
        {
            int bit = length >> 1;
            while ((j & bit) != 0)
            {
                j ^= bit;
                bit >>= 1;
            }

            j ^= bit;
            if (i < j)
            {
                (real[i], real[j]) = (real[j], real[i]);
                (imaginary[i], imaginary[j]) = (imaginary[j], imaginary[i]);
            }
        }

        // 蝶形运算。
        for (int size = 2; size <= length; size <<= 1)
        {
            int half = size >> 1;
            double angleStep = -2.0 * Math.PI / size;
            double twiddleReal = Math.Cos(angleStep);
            double twiddleImaginary = Math.Sin(angleStep);

            for (int offset = 0; offset < length; offset += size)
            {
                double wReal = 1.0;
                double wImaginary = 0.0;

                for (int k = 0; k < half; k++)
                {
                    int even = offset + k;
                    int odd = even + half;

                    double tReal = (wReal * real[odd]) - (wImaginary * imaginary[odd]);
                    double tImaginary = (wReal * imaginary[odd]) + (wImaginary * real[odd]);

                    real[odd] = real[even] - tReal;
                    imaginary[odd] = imaginary[even] - tImaginary;
                    real[even] += tReal;
                    imaginary[even] += tImaginary;

                    double nextReal = (wReal * twiddleReal) - (wImaginary * twiddleImaginary);
                    wImaginary = (wReal * twiddleImaginary) + (wImaginary * twiddleReal);
                    wReal = nextReal;
                }
            }
        }
    }
}
