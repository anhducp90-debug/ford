# Hướng dẫn cho Claude

Đọc trước khi làm bất kỳ việc gì: [`docs/VAI_TRO_VA_KIM_CHI_NAM.md`](docs/VAI_TRO_VA_KIM_CHI_NAM.md). Tài liệu này quy định vai trò, quyền hạn của Claude và kim chỉ nam sản phẩm.

Quy tắc cứng:
- Trả lời chủ dự án bằng tiếng Việt.
- Không build hoặc đóng gói bộ cài (dotnet publish, makensis) khi chưa được yêu cầu. Chạy test, chạy thử giao diện, chụp màn hình thì được.
- Làm đúng phạm vi được yêu cầu. Muốn thêm trường, màn hình hay báo cáo thì đề xuất trước.
- Trước khi báo cáo: chạy test Core và Data, UiSmoke, UiTrial, và tự xem ảnh chụp màn hình.
- Trước khi đóng gói bộ cài: chạy `tools/kiem_tra_phat_hanh.sh`, phải ĐẠT TẤT CẢ (xem [`docs/PHAT_HANH.md`](docs/PHAT_HANH.md)). Sửa lỗi: viết bài kiểm tra tái hiện lỗi trước (mã cũ phải không đạt), rồi mới sửa.
- Không đưa dữ liệu khách hàng thật, khóa ký riêng hay thông tin cá nhân vào repo.
- Quyết định nghiệp vụ đã chốt: [`docs/QUYET_DINH_VA_THIET_KE.md`](docs/QUYET_DINH_VA_THIET_KE.md).
