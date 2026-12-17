using System;
using System.Linq;

namespace BetterGenshinImpact.GameTask.AutoFishing;

/// <summary>
/// copy from https://github.com/myHuTao-qwq/HutaoFisher/blob/master/src/rodnet.cpp
/// 
/// The following is an interview with hutaofisher:
/// 
/// Modify my qq nickname: 03-20 00:22:48
/// If you have any questions, you can ask me. As long as I'm at my workstation instead of battling wits with XXXX in the laboratory, I'll answer you.
/// 
/// Well, my algorithm has several assumptions that seem quite intuitive.
/// 
/// That is, whether the fish will bite the hook when you cast the rod depends on the distance from the landing point of the bait to the fish.
/// 
/// The distance here is the projection of the difference between the (x, y, z) coordinates of the bait landing point and the (x, y, z) coordinates of the fish on the xy plane (horizontal plane)
/// 
/// Now the question becomes how to estimate these two coordinates
/// 
/// Here we first agree that the x-axis is the line parallel to the long side of the screen on the horizontal plane, the y-axis is the line on the short side of the screen, and the remaining z is the direction to the sky in the game.
/// 
/// Then experience tells me that the x of the bait landing ring is almost 0
/// 
/// We can then use the length and width of the bait landing ring to calculate y and z.
/// 
/// Then approximate the center of the bouding box of the fish to be the point where the fish calculates the hook bite. At the same time, approximate the z of all fish in a large category to be the same (this parameter can be learned), so we can also calculate the xyz of the fish.
/// 
/// The last step is to calculate the corresponding projection distance and then perform linear regression to get the three categories of too close, just right and too far.
/// 
/// tmd Today I realized that XXXX is not XXXX
/// 
/// Oh, after reaching this step, the rest is very stupid. If you are far away, move closer. If you are close, move further away. Adjusting the parameters is almost done.
/// 
/// *Some interviews were added later:
/// 
/// Well, in short, it is required that those who do not bite the hook cannot be identified as those who bite the hook, but those who bite the hook can be identified as those who do not bite the hook.
/// 
/// Then visualize the results of onehot at different distances. Add an offset to make the model output results ensure that the distance range can be as small as possible while ensuring that the distance can be predicted exactly.
/// </summary>
public class RodNet
{
    const double alpha = 1734.34 / 2.5;
    // fitted parameters
    public static readonly double[] dz = {1.0307939, 1.5887239,  1.4377865, 0.8548809,
                                   1.8640924, -0.1687729, 1.8621461, 0.7167622,
                                   1.7071064, 1.8727832,  0.5531539};
    public static readonly double[] h_coeff = {0.5840698,  0.8029298,  0.6090596,
                                        -0.1390072, 0.7214464,  -0.6076725,
                                        0.3286690,  -0.2991239, 0.6072225,
                                        0.7662407,  -0.3689651};
    public static readonly double[,] weight = {{0.7779633, -1.7124480, 2.7366412},
                                          {-0.0381155, -1.6536976, 3.5904298},
                                          {0.1947731, -0.0445049, 0.8416666},
                                          {-0.0331017, -1.3641578, 1.2834741},
                                          {1.0268835, -1.6553984, 2.9930501},
                                          {0.0108103, -0.8515291, 1.0032536},
                                          {-0.0746362, -0.9677668, 0.7450780},
                                          {0.7382144, -9.5275803, 2.6134675},
                                          {-0.3597502, -1.7422760, 1.4354013},
                                          {-0.0578425, -2.0274212, 1.7173727},
                                          {-0.1225260, -1.0630554, 1.2958838}};
    public static readonly double[,] bias = {{3.1733532, 9.3601589, -11.0612173},
                                        {6.4961057, 11.2683334, -13.7752209},
                                        {2.3662698, 2.4709859, -2.5402584},
                                        {2.4701204, 8.5112562, -7.6070199},
                                        {0.9597272, 8.9189463, -11.9037018},
                                        {2.1239815, 5.8446727, -5.7748013},
                                        {2.1403685, 5.5432696, -4.0048418},
                                        {-9.0128260, 28.4402637, -24.2205143},
                                        {5.2072763, 8.6428480, -9.2946615},
                                        {4.9253063, 11.4634714, -9.4336052},
                                        {5.2460732, 7.7711511, -7.5998945}};


    public static readonly double[] offset = { 0.8, 0.4, 0.35, 0.35, 0.6, 0.3, 0.3, 0.8, 0.8, 0.8, 0.8 };

    static void Softmax(double[] dst, double[] x, int n)
    {
        double sum = 0;
        for (int i = 0; i < n; i++)
        {
            dst[i] = Math.Exp(x[i]);
            sum += dst[i];
        }
        for (int i = 0; i < n; i++)
        {
            dst[i] /= sum;
        }
    }

    public virtual int GetRodState(RodInput input)
    {
        double[] pred = ComputeScores(input);

        return Array.IndexOf(pred, pred.Max());
    }

    public static double[] ComputeScores(RodInput input)
    {
        var (y0, z0, t, u, v, h) = GetRodStatePreProcess(input);

        v -= h * h_coeff[input.fish_label];
        double x, y, dist;

        x = u * (z0 + dz[input.fish_label]) * Math.Sqrt(1 + t * t) / (t - v);
        y = (z0 + dz[input.fish_label]) * (1 + t * v) / (t - v);
        dist = Math.Sqrt(x * x + (y - y0) * (y - y0));

        int fish_label = input.fish_label;

        double[] logits = new double[3];
        for (int i = 0; i < 3; i++)
        {
            logits[i] = weight[fish_label, i] * dist + bias[fish_label, i];
        }

        double[] pred = new double[3];
        Softmax(pred, logits, 3);
        pred[0] -= offset[fish_label]; // to make the prediction more precise when deployed

        return pred;
    }

    /// <summary>
    /// Calculate y0z0t, uv, h based on the coordinates of rod and fish
    /// </summary>
    /// <param name="input"></param>
    /// <returns>y0, z0, t, u, v, h</returns>
    public static (double, double, double, double, double, double) GetRodStatePreProcess(RodInput input)
    {
        /*
         * The following are comments on the meaning of some variables in hutaofisher's code
            # uv: screen coordinate of bbox center of the fish
            # abv0: rod shape and center coordinate in screen
        */
        double a, b, v0, u, v, h;

        a = (input.rod_x2 - input.rod_x1) / 2 / alpha;
        b = (input.rod_y2 - input.rod_y1) / 2 / alpha;
        h = (input.fish_y2 - input.fish_y1) / 2 / alpha;

        if (a < b)
        {
            b = Math.Sqrt(a * b);
            a = b + 1e-6;
        }
        v0 = (288 - (input.rod_y1 + input.rod_y2) / 2) / alpha;
        u = (input.fish_x1 + input.fish_x2 - input.rod_x1 - input.rod_x2) / 2 / alpha;
        v = (288 - (input.fish_y1 + input.fish_y2) / 2) / alpha;
        double y0, z0, t;

        y0 = Math.Sqrt(Math.Pow(a, 4) - b * b + a * a * (1 - b * b + v0 * v0)) / (a * a);
        z0 = b / (a * a);
        t = a * a * (y0 * b + v0) / (a * a - b * b);

        return (y0, z0, t, u, v, h);
    }
}