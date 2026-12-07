using Xunit;

namespace QuanLyNPL.Data.Tests;

/// <summary>
/// Nhóm test đổi trạng thái tĩnh dùng chung (MasterData.Locked, MachineIdentity.Current, MachineLock).
/// Không chạy song song với BẤT KỲ test nào khác: test khác cài gói / xóa chứng từ trong lúc khóa sẽ đọc nhầm trạng thái
/// (vd. ConfigService.Apply gọi MachineLock.Check làm bật chế độ chỉ xem toàn cục) – gây lỗi ngẫu nhiên.
/// </summary>
[CollectionDefinition("MasterData", DisableParallelization = true)]
public sealed class MasterDataCollection { }
