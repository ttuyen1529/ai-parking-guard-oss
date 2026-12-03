namespace Apg.Core.Tracking;

/// <summary>
/// Bộ lọc Kalman vận tốc không đổi trên (cx, cy, a = w/h, h) như ByteTrack/DeepSORT gốc:
/// trạng thái 8 chiều [cx, cy, a, h, vx, vy, va, vh], nhiễu tỉ lệ theo chiều cao (1/20 vị trí, 1/160 vận tốc).
/// </summary>
public static class KalmanXyah
{
    private const double StdPos = 1.0 / 20;
    private const double StdVel = 1.0 / 160;

    public static (double[] Mean, double[] Cov) Initiate(double[] xyah)
    {
        var mean = new double[8];
        Array.Copy(xyah, mean, 4);
        double[] std =
        [
            2 * StdPos * xyah[3], 2 * StdPos * xyah[3], 1e-2, 2 * StdPos * xyah[3],
            10 * StdVel * xyah[3], 10 * StdVel * xyah[3], 1e-5, 10 * StdVel * xyah[3],
        ];
        var cov = new double[64];
        for (var i = 0; i < 8; i++)
        {
            cov[(i * 8) + i] = std[i] * std[i];
        }

        return (mean, cov);
    }

    public static void Predict(double[] mean, double[] cov)
    {
        var h = mean[3];
        double[] std = [StdPos * h, StdPos * h, 1e-2, StdPos * h, StdVel * h, StdVel * h, 1e-5, StdVel * h];

        // x = F x, với F = [[I, I], [0, I]].
        for (var i = 0; i < 4; i++)
        {
            mean[i] += mean[i + 4];
        }

        // P = F P Fᵀ + Q.
        var fp = new double[64];
        for (var r = 0; r < 8; r++)
        {
            for (var c = 0; c < 8; c++)
            {
                fp[(r * 8) + c] = cov[(r * 8) + c] + (r < 4 ? cov[((r + 4) * 8) + c] : 0);
            }
        }

        for (var r = 0; r < 8; r++)
        {
            for (var c = 0; c < 8; c++)
            {
                cov[(r * 8) + c] = fp[(r * 8) + c] + (c < 4 ? fp[(r * 8) + c + 4] : 0);
            }
        }

        for (var i = 0; i < 8; i++)
        {
            cov[(i * 8) + i] += std[i] * std[i];
        }
    }

    public static void Update(double[] mean, double[] cov, double[] xyah)
    {
        var h = mean[3];
        double[] std = [StdPos * h, StdPos * h, 1e-1, StdPos * h];

        // S = H P Hᵀ + R (khối 4×4 trên-trái của P).
        var s = new double[16];
        for (var r = 0; r < 4; r++)
        {
            for (var c = 0; c < 4; c++)
            {
                s[(r * 4) + c] = cov[(r * 8) + c];
            }

            s[(r * 4) + r] += std[r] * std[r];
        }

        var sInv = Invert4(s);

        // K = P Hᵀ S⁻¹ (8×4).
        var k = new double[32];
        for (var r = 0; r < 8; r++)
        {
            for (var c = 0; c < 4; c++)
            {
                double v = 0;
                for (var j = 0; j < 4; j++)
                {
                    v += cov[(r * 8) + j] * sInv[(j * 4) + c];
                }

                k[(r * 4) + c] = v;
            }
        }

        var innov = new double[4];
        for (var i = 0; i < 4; i++)
        {
            innov[i] = xyah[i] - mean[i];
        }

        for (var r = 0; r < 8; r++)
        {
            for (var c = 0; c < 4; c++)
            {
                mean[r] += k[(r * 4) + c] * innov[c];
            }
        }

        // P = P − K H P (H P là 4 hàng đầu của P).
        var kp = new double[64];
        for (var r = 0; r < 8; r++)
        {
            for (var c = 0; c < 8; c++)
            {
                double v = 0;
                for (var j = 0; j < 4; j++)
                {
                    v += k[(r * 4) + j] * cov[(j * 8) + c];
                }

                kp[(r * 8) + c] = v;
            }
        }

        for (var i = 0; i < 64; i++)
        {
            cov[i] -= kp[i];
        }
    }

    private static double[] Invert4(double[] m)
    {
        var a = new double[4, 8];
        for (var r = 0; r < 4; r++)
        {
            for (var c = 0; c < 4; c++)
            {
                a[r, c] = m[(r * 4) + c];
            }

            a[r, r + 4] = 1;
        }

        for (var c = 0; c < 4; c++)
        {
            var p = c;
            for (var r = c + 1; r < 4; r++)
            {
                if (Math.Abs(a[r, c]) > Math.Abs(a[p, c]))
                {
                    p = r;
                }
            }

            for (var j = 0; j < 8; j++)
            {
                (a[c, j], a[p, j]) = (a[p, j], a[c, j]);
            }

            var d = a[c, c];
            for (var j = 0; j < 8; j++)
            {
                a[c, j] /= d;
            }

            for (var r = 0; r < 4; r++)
            {
                if (r == c)
                {
                    continue;
                }

                var f = a[r, c];
                for (var j = 0; j < 8; j++)
                {
                    a[r, j] -= f * a[c, j];
                }
            }
        }

        var inv = new double[16];
        for (var r = 0; r < 4; r++)
        {
            for (var c = 0; c < 4; c++)
            {
                inv[(r * 4) + c] = a[r, c + 4];
            }
        }

        return inv;
    }
}
