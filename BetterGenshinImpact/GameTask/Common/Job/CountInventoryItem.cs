using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.GameTask.AutoArtifactSalvage;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Model.GameUI;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Script.Dependence;
using BetterGenshinImpact.GameTask.SoloTask;

namespace BetterGenshinImpact.GameTask.Common.Job
{
    /// <summary>
    /// Backpack items: Scan the target items according to the backpack page and identify the quantity
    /// </summary>
    internal class CountInventoryItem : ISoloTask<CountInventoryItemParam, InventoryCountData>
    {
        private readonly ILogger logger = App.GetLogger<CountInventoryItem>();

        /// <summary>
        /// The operating environment used for this run
        /// </summary>
        private readonly GameRuntime _runtime;
        private IInputChannel input => InputHub.Foreground;
        private CancellationToken ct;

        /// <summary>
        /// Specify the backpack page to be scanned. If it is empty, it will be automatically grouped according to the page where the items are located; assigned by parameters at the beginning of RunAsync
        /// </summary>
        private GridScreenName? gridScreenName;

        /// <summary>
        /// The name of the target item after deduplication; assigned by parameters at the beginning of RunAsync
        /// </summary>
        private IReadOnlyCollection<string> itemNames = [];

        /// <summary>
        /// Item icon identification method; assigned by parameters at the beginning of RunAsync
        /// </summary>
        private ItemIconRecognitionMode iconRecognitionMode;

        /// <summary>
        /// Whether to end the scan early by sorting items; assigned by parameters at the beginning of RunAsync
        /// </summary>
        private bool stopByItemSort;

        /// <summary>
        /// Create a backpack item task
        /// </summary>
        /// <param name="runtime">The operating environment used for this operation</param>
        public CountInventoryItem(GameRuntime runtime)
        {
            _runtime = runtime;
        }

        /// <summary>
        /// Verify parameters and read them into fields. When the parameters are invalid, the original exception-throwing behavior is maintained, allowing the JS script to detect errors in the original way.
        /// </summary>
        /// <param name="param">Task parameters</param>
        /// The <exception cref="ArgumentNullException"> parameter is empty. </exception>
        /// <exception cref="ArgumentException">The target item list is empty or contains empty names. </exception>
        private void Initialize(CountInventoryItemParam param)
        {
            if (param == null)
            {
                throw new ArgumentNullException(nameof(param));
            }

            param.Validate();

            this.gridScreenName = param.GridScreenName;
            // Deduplication of target items to avoid scanning the same item repeatedly
            List<string> distinctItemNames = param.ItemNames.Distinct().ToList();
            if (distinctItemNames.Count != param.ItemNames.Count)
            {
                logger.LogWarning("There are duplicate names in the target item list, which have been automatically removed: {original} → {distinct}", param.ItemNames.Count, distinctItemNames.Count);
            }
            this.itemNames = distinctItemNames;
            this.iconRecognitionMode = param.IconRecognitionMode;
            this.stopByItemSort = param.StopByItemSort;
        }

        /// <summary>
        /// Scan the backpack page by page and count the number of target items.
        /// </summary>
        /// <param name="param">Task parameters</param>
        /// <param name="ct">Cancel token</param>
        /// <returns>Success is returned at the end of the scan, and the data contains the number of items found; items not found are not included in the results. </returns>
        public async Task<SoloTaskResult<InventoryCountData>> RunAsync(CountInventoryItemParam param, CancellationToken ct)
        {
            this.ct = ct;
            Initialize(param);

            //Construct scan batch
            List<(GridScreenName Page, List<string> PageItemNames)> pageBatches = BuildPageBatches();
            using IItemIconRecognizer iconRecognizer = ItemIconRecognizerFactory.Create(this.iconRecognitionMode);
            Dictionary<string, int> results = new();
            await new ReturnMainUiTask(_runtime).Start(ct);

            //Scan page by page
            for (int i = 0; i < pageBatches.Count; i++)
            {
                var (page, pageItemNames) = pageBatches[i];

                logger.LogInformation("Looking for {first} etc. in {page}, a total of {count} items...", page, pageItemNames.First(), pageItemNames.Count);

                if (i == 0)
                {
                    await AutoArtifactSalvageTask.OpenInventory(_runtime, page, input, logger, this.ct);
                }
                else
                {
                    await AutoArtifactSalvageTask.SwitchInventoryTab(_runtime, page, input, logger, this.ct);
                }

                await ScanPageForTargets(iconRecognizer, page, pageItemNames, results);

                var pageNotFound = pageItemNames.Except(results.Keys).ToList();
                if (pageNotFound.Count > 0)
                {
                    logger.LogInformation("{name} not found in {page}", page, string.Join(", ", pageNotFound));
                }

            }

            await new ReturnMainUiTask(_runtime).Start(ct);
            return SoloTaskResult.Success(new InventoryCountData { Counts = results },
                $"turn up{results.Count}/{this.itemNames.Count}class items");
        }

        /// <summary>
        /// Construct a scan batch: When gridScreenName is passed in, a single batch is constructed directly; if gridScreenName is not passed in, it is automatically grouped by the backpack page.
        /// </summary>
        /// <returns>Batch list sorted by backpack page order. </returns>
        private List<(GridScreenName Page, List<string> PageItemNames)> BuildPageBatches()
        {

            if (this.gridScreenName.HasValue)
            {
                return [(this.gridScreenName.Value, this.itemNames.ToList())];
            }

            // When gridScreenName is not passed in, it will automatically be grouped by the backpack page.
            var batchesByPage = new Dictionary<GridScreenName, List<string>>();
            List<string> skipped = [];
            foreach (string name in this.itemNames)
            {
                if (ItemMetadataCache.TryGetPage(name, out GridScreenName page))
                {
                    if (!batchesByPage.TryGetValue(page, out var list))
                    {
                        list = [];
                        batchesByPage[page] = list;
                    }
                    list.Add(name);
                }
                else
                {
                    skipped.Add(name);
                }
            }

            if (skipped.Count > 0)
            {
                throw new InvalidOperationException($"The following target items cannot be parsed from the backpack page: {string.Join(", ", skipped)}");
            }

            var pageBatches = new List<(GridScreenName Page, List<string> PageItemNames)>();
            foreach (GridScreenName page in Enum.GetValues<GridScreenName>().OrderBy(p => (int)p))
            {
                if (batchesByPage.TryGetValue(page, out var list))
                {
                    pageBatches.Add((page, list));
                }
            }

            if (pageBatches.Count == 0)
            {
                throw new InvalidOperationException("Unable to parse the backpack page for any of the target items");
            }

            return pageBatches;
        }

        /// <summary>
        /// Scan the target item on the current page
        /// </summary>
        /// <param name="iconRecognizer">Item icon recognizer. </param>
        /// <param name="page">Current scanned page. </param>
        /// <param name="pageItemNames">List of target item names on this page. </param>
        /// <param name="results">Cumulative result dictionary. </param>
        private async Task ScanPageForTargets(IItemIconRecognizer iconRecognizer, GridScreenName page, List<string> pageItemNames, Dictionary<string, int> results)
        {
            GridScreen gridScreen = new GridScreen(_runtime, CreateGridParams(page), logger, ct);
            gridScreen.OnAfterTurnToNewPage += GridScreen.DrawItemsAfterTurnToNewPage;
            gridScreen.OnBeforeScroll += () => _runtime.MaskWindowDrawingBoard.ClearAll();

            // The target item has not been found on this page
            List<string> notFound = pageItemNames.Where(name => !results.ContainsKey(name)).ToList();

            try
            {
                // If the weapon page contains weapon experience props, just turn to the bottom of the page.
                bool hasOre = pageItemNames.Any(name => name.StartsWith("For precision forging"));
                if (page == GridScreenName.Weapons && hasOre)
                {
                    await PreScrollToBottomForWeaponOre();
                }

                int? maxSortOfItem = ComputeMaxSortOfItem(page, pageItemNames);

                await foreach ((ImageRegion pageRegion, Rect itemRect) in gridScreen)
                {
                    using ImageRegion itemRegion = pageRegion.DeriveCrop(itemRect);
                    string? predName = RecognizeItemName(itemRegion, iconRecognizer);
                    if (predName == null)
                    {
                        continue;
                    }

                    // The order of backpack items is fixed; if the target is not found after traversing the items that are sorted later than the target, you can exit the scan early.
                    if (maxSortOfItem.HasValue
                        && ItemMetadataCache.TryGetSortOrder(predName, out int predSort)
                        && predSort > maxSortOfItem.Value)
                    {
                        logger.LogInformation("It was recognized that items in page {name} are sorted (sort_order={sort}) exceeding the threshold {threshold}, and the {page} scan ended early.", predName, predSort, maxSortOfItem.Value, page);
                        break;
                    }

                    if (pageItemNames.Contains(predName) && !results.ContainsKey(predName))
                    {
                        int count = ReadItemCount(itemRegion);
                        results.TryAdd(predName, count);
                        notFound.RemoveAll(n => n == predName);

                        if (notFound.Count == 0)
                        {
                            break;
                        }
                    }
                }
            }
            finally
            {
                _runtime.MaskWindowDrawingBoard.ClearAll();
            }
        }

        private int? ComputeMaxSortOfItem(GridScreenName page, List<string> pageItemNames)
        {
            if (!this.stopByItemSort)
            {
                return null;
            }

            int maxSort = int.MinValue;
            foreach (string pageItemName in pageItemNames)
            {
                if (!ItemMetadataCache.TryGetSortOrder(pageItemName, out int sort))
                {
                    logger.LogWarning("Unable to obtain the sort value of target item {name} at {page}, do not enable early end of scan in item order", pageItemName, page);
                    return null;
                }
                if (sort > maxSort)
                {
                    maxSort = sort;
                }
            }
            return maxSort;
        }

        private GridParams CreateGridParams(GridScreenName page)
        {
            return GridParams.Templates[page];
        }

        private async Task PreScrollToBottomForWeaponOre()
        {
            // Long press the bottom of the sliding bar, quickly turn the page to the bottom, and then continue scrolling to ensure that you are on the last page.
            _runtime.GameRegion1080PPosMove(1289, 936);
            try
            {
                GlobalMethod.LeftButtonDown();
                await _runtime.Delay(2000, ct);
            }
            finally
            {
                GlobalMethod.LeftButtonUp();
            }
            var gridScroller = new GridScroller(_runtime, GridParams.Templates[GridScreenName.Weapons], logger, input, ct);
            while (await gridScroller.TryVerticalScollDown((src, columns) => GridScreen.GridEnumerator.GetGridItems(src, columns)))
            {
                await _runtime.Delay(300, ct);
            }
        }

        private static string? RecognizeItemName(ImageRegion itemRegion, IItemIconRecognizer iconRecognizer)
        {
            using Mat icon = itemRegion.SrcMat.GetGridIcon();
            return iconRecognizer.Recognize(icon);
        }

        private int ReadItemCount(ImageRegion itemRegion)
        {
            using GridItemCountRecognitionResult result =
                GridItemCountRecognizer.RecognizeCropped(itemRegion.SrcMat, OcrFactory.Paddle);
            if (result.Count >= 0)
            {
                return result.Count;
            }

            logger.LogWarning("The quantity cannot be recognized, OCR original text: {Text}, reason: {Reason}", result.RawText, result.Reason);
            return -2;
        }
    }
}
