using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Service.Model.MihoyoMap.Requests;
using BetterGenshinImpact.Service.Model.MihoyoMap.Responses;

namespace BetterGenshinImpact.Service.Interface
{
    public interface IMihoyoMapApiService
    {
        /**
         * Get point type tree
         */
        Task<ApiResponse<LabelTreeData>> GetLabelTreeAsync(LabelTreeRequest request, CancellationToken ct = default);
        /**
         * Get point information details
         */
        Task<ApiResponse<PointInfoData>> GetPointInfoAsync(PointInfoRequest request, CancellationToken ct = default);
        /**
         * Get all points through parent type
         */
        Task<ApiResponse<PointListData>> GetPointListAsync(PointListRequest request, CancellationToken ct = default);
    }
}
