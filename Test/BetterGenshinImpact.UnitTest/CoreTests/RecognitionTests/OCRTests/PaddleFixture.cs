using BetterGenshinImpact.Core.Recognition.ONNX;
using System.Collections.Concurrent;
using BetterGenshinImpact.Core.Recognition.OCR.Paddle;

namespace BetterGenshinImpact.UnitTest.CoreTests.RecognitionTests.OCRTests
{
    public class PaddleFixture
    {
        private readonly ConcurrentDictionary<string, PaddleOcrService> _paddleOcrServices = new();

        /// <summary>
        /// Get a CPU-only OCR service. The main program only has built-in PP-OCRv6, V4, V5 and multi-language models have been moved into plug-ins.
        /// Both parameters are reserved only for compatibility with existing use cases and no longer affect the used model.
        /// </summary>
        public PaddleOcrService Get(string cultureInfoName = "zh-Hans", string version = "V6")
        {
            return _paddleOcrServices.GetOrAdd("V6", _ =>
            {
                lock (_paddleOcrServices)
                {
                    return new PaddleOcrService(new BgiOnnxSessionFactory(new FakeLogger<BgiOnnxFactory>(),
                            ResolvedInferenceRuntime.Cpu()),
                        PaddleOcrService.PaddleOcrModelType.V6);
                }
            });
        }
    }
}
