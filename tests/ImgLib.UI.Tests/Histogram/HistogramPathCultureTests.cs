using System.Globalization;
using System.Text.RegularExpressions;
using ImgLib.UI.ViewModels;

namespace ImgLib.UI.Tests.Histogram;

/// <summary>
/// B4-10：验证直方图路径坐标使用不变区域与固定 F1，在逗号/点号小数区域产出完全一致的合法路径。
/// 每个用例保存并恢复原始 Culture，避免并行测试污染。
/// </summary>
public sealed class HistogramPathCultureTests
{
    private static readonly object CultureLock = new();

    [Fact]
    public void PathTextIsIdenticalAcrossCultures()
    {
        int[] histogram = new int[256];
        histogram[100] = 50;
        histogram[200] = 80;
        int maxValue = 80;

        lock (CultureLock)
        {
            CultureInfo originalCulture = CultureInfo.CurrentCulture;
            CultureInfo originalUiCulture = CultureInfo.CurrentUICulture;
            try
            {
                SetCulture(CultureInfo.InvariantCulture);
                string invariantText = HistogramViewModel.GenerateHistogramPath(histogram, maxValue);

                // 结构合法、坐标均为点号小数、逗号仅作 x/y 分隔
                Assert.Matches(
                    @"^M 0,1000\.0 (?:L [0-9]+\.[0-9],[0-9]+\.[0-9] ){256}L 1000\.0,1000\.0 Z$",
                    invariantText);
                Assert.Equal(258, invariantText.Count(ch => ch == ','));

                // 关键坐标点与内容一致（不因区域偏移）
                Assert.Contains("L 392.2,375.0 ", invariantText); // bin=100: x≈392.2，y=375.0
                Assert.Contains("L 784.3,0.0 ", invariantText);   // bin=200: y=0.0（峰值）

                foreach (string cultureName in new[] { "fr-FR", "de-DE" })
                {
                    SetCulture(CultureInfo.GetCultureInfo(cultureName));
                    string localizedText = HistogramViewModel.GenerateHistogramPath(histogram, maxValue);
                    // 与不变区域完全一致即证明未引入小数逗号或坐标偏移
                    Assert.Equal(invariantText, localizedText);
                }
            }
            finally
            {
                SetCulture(originalCulture);
                CultureInfo.CurrentUICulture = originalUiCulture;
            }
        }
    }

    [Fact]
    public void CoordinatesRoundTripUnderInvariantParsing()
    {
        int[] histogram = new int[256];
        histogram[100] = 50;
        histogram[200] = 80;

        string path = HistogramViewModel.GenerateHistogramPath(histogram, 80);
        Match match = Regex.Match(path, @"L 392\.2,375\.0 ");

        Assert.True(match.Success);
        Assert.True(double.TryParse("392.2", NumberStyles.Float, CultureInfo.InvariantCulture, out double x));
        Assert.True(double.TryParse("375.0", NumberStyles.Float, CultureInfo.InvariantCulture, out double y));
        Assert.Equal(392.2, x, 3);
        Assert.Equal(375.0, y, 3);
    }

    [Fact]
    public void EmptyHistogramReturnsEmptyPathRegardlessOfCulture()
    {
        lock (CultureLock)
        {
            CultureInfo originalCulture = CultureInfo.CurrentCulture;
            try
            {
                SetCulture(CultureInfo.GetCultureInfo("fr-FR"));
                Assert.Equal(string.Empty, HistogramViewModel.GenerateHistogramPath(new int[256], 0));
            }
            finally
            {
                SetCulture(originalCulture);
            }
        }
    }

    private static void SetCulture(CultureInfo culture)
    {
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }
}
