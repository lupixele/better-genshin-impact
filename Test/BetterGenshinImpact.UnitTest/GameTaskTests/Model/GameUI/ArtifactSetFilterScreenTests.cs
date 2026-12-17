using BetterGenshinImpact.GameTask.Model.GameUI;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.Model.GameUI
{
    public class ArtifactSetFilterScreenTests
    {
        [Theory]
        [InlineData(@"GameUI\ArtifactSetFilterBright.png", 20, 2)]
        [InlineData(@"GameUI\ArtifactSetFilterDark.png", 20, 2)]
        [InlineData(@"GameUI\ArtifactSetFilterBlack.png", 20, 2)]   // Only a special case with fewer items (12) can be identified, which is used to verify the completion effect of the Cell clustering algorithm.
        /// <summary>
        /// Test the items in the filtering interface for obtaining the Holy Relic Set, the results should be correct
        /// </summary>
        public void GetGridItems_ShouldBeRight(string screenshot, int count, int columns)
        {
            //
            using Mat mat = new Mat(@$"..\..\..\Assets\{screenshot}");

            //
            var result = ArtifactSetFilterScreen.GetGridItems(mat, columns);

            //
            Assert.Equal(count, result.Count());
        }
    }
}
