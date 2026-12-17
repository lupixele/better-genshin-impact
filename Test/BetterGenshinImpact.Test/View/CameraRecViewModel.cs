using BetterGenshinImpact.Test.Simple.MiniMap;
using OxyPlot;
using OxyPlot.Series;

namespace BetterGenshinImpact.Test.View;

internal class CameraRecViewModel
{
    public PlotModel LeftModel { get; private set; }
    public PlotModel RightModel { get; private set; }
    public PlotModel AllModel { get; private set; }

    public CameraRecViewModel()
    {
        var data = CameraOrientationTest.Test1();

        LeftModel = BuildModel(data.Item1, "左");
        RightModel = BuildModel(data.Item2, "右(左移90度后)");
        AllModel = BuildModel(data.Item3, "乘积");
    }

    public PlotModel BuildModel(int[] data, string name)
    {
        // Create a line chart
        var series = new LineSeries();
        for (int i = 0; i < data.Length; i++)
        {
            series.Points.Add(new DataPoint(i, data[i]));
        }

        // Create a drawing model and add a line chart
        var plotModel = new PlotModel();
        plotModel.Series.Add(series);

        // Set chart title
        plotModel.Title = name;
        return plotModel;
    }
}
