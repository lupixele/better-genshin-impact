using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Recognition.ONNX;
using BetterGenshinImpact.GameTask.AutoFishing;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.UnitTest.CoreTests.RecognitionTests.OCRTests;
using BetterGenshinImpact.UnitTest.GameTaskTests.GetGridIconsTests;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.AutoFishingTests
{
    [Collection("Init Collection")]
    public partial class BehavioursTests
    {
#pragma warning disable CS8618 // Non-nullable fields must contain non-null values ​​when exiting the constructor. Consider adding the "required" modifier or declaring it nullable.
        private static BgiYoloPredictor predictor;
#pragma warning restore CS8618 // Non-nullable fields must contain non-null values ​​when exiting the constructor. Consider adding the "required" modifier or declaring it nullable.

        private readonly PaddleFixture paddle;
        private static readonly Lazy<ItemRecognizer> itemRecognizerLazy = new(() => new ItemRecognizer());
        private static ItemRecognizer itemRecognizer => itemRecognizerLazy.Value;


        public BehavioursTests(PaddleFixture paddle, GridIconModelFixture iconModel)
        {
            this.paddle = paddle;
        }

        private IOcrService OcrService => paddle.Get();

        private static BgiYoloPredictor Predictor
        {
            get
            {
                return LazyInitializer.EnsureInitialized(ref predictor,
                    () => new BgiOnnxSessionFactory(new FakeLogger<BgiOnnxFactory>(), ResolvedInferenceRuntime.Cpu())
                        .CreateYoloPredictor(BgiOnnxModel.BgiFish));
            }
        }
    }
}
