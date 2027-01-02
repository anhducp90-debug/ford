# GarmentStock – Vai trò của Claude & Kim chỉ nam sản phẩm (v2, 12/2026)

> Tài liệu gốc của dự án. Viết từ góc nhìn **thủ kho xưởng may gia công**, tổng hợp mọi yêu cầu, phản hồi và quyết định từ đầu dự án (`docs/QUYET_DINH_VA_THIET_KE.md`).
> Chủ dự án duyệt và sửa tài liệu này; Claude không tự ý đổi các phần đã chốt. Các điểm mở của dự thảo đã được chủ dự án chốt (Phần 12).
> **Đây là ứng dụng quản lý KHO**: mọi luồng hàng (NPL, việc, thành phẩm) đi qua kho bằng chứng từ.
> Thứ tự ưu tiên khi mâu thuẫn: **Kim chỉ nam (tài liệu này) → Quyết định đã chốt → Yêu cầu mới trong hội thoại.** Yêu cầu mới trái kim chỉ nam thì phải hỏi lại, không tự làm.

---

## Phần 1. Bối cảnh: kho của một xưởng may gia công

1. **NPL là tài sản của khách hàng**, không phải của xưởng. Xưởng nhận NPL theo từng lô khách giao, may theo đơn, cuối đơn phải **quyết toán** với khách: nhận bao nhiêu, dùng bao nhiêu, hao hụt bao nhiêu, còn bao nhiêu để trả hoặc chuyển đơn khác.
2. **Đơn hàng là trần.** Số lượng đơn (theo mã hàng, chủng loại, size) là giới hạn trên cho mọi lần cấp NPL và mọi lần nhập thành phẩm.
3. **NPL đi qua nhiều khâu**: kho → tổ cắt (BOM Tổ cắt) → chuyền may (BOM Sản xuất) → tổ hoàn thiện / đóng gói (BOM Đóng gói) → kho thành phẩm → khách. Một đơn do nhiều tổ cùng làm, cấp nhiều đợt.
4. **Nỗi đau hằng ngày của thủ kho:**
   - Không biết đơn nào thiếu NPL, thiếu bao nhiêu, để báo khách giao bù kịp, tránh dừng chuyền.
   - Không biết với NPL đang có thì may được tối đa bao nhiêu, bị giới hạn bởi mã nào.
   - Cấp cho tổ không kiểm soát được: cấp vượt đơn, tổ này dư, tổ kia thiếu.
   - Hao hụt vượt định mức đến cuối đơn mới lộ.
   - Cuối đơn không quyết toán được với khách.
   - Thành phẩm nhập về không khớp số đã cấp NPL; đóng thùng, giao hàng theo đợt khó theo dõi.
   - Sổ sách, Excel rời rạc, nhập liệu nhiều, phụ thuộc trí nhớ một người.

## Phần 2. Mục đích và giá trị cốt lõi

**Mục đích:** giúp thủ kho xưởng may gia công **kiểm soát NPL và thành phẩm của khách hàng theo từng đơn**, từ lúc nhận NPL đến lúc giao thành phẩm và quyết toán: không thiếu hàng làm dừng chuyền, không thất thoát, quyết toán minh bạch.

**Năm giá trị cốt lõi** (mọi thay đổi phải giữ được cả năm):

| # | Giá trị | Nghĩa là |
|---|---|---|
| G1 | **Đúng số liệu** | Một con số giống nhau trên mọi màn hình, phiếu in, báo cáo. Có test tự động cho từng quy tắc. |
| G2 | **Kiểm soát theo đơn** | Mọi số liệu xoay quanh đơn hàng và nơi nhận (tổ). Đơn là trần. |
| G3 | **Đơn giản cho thủ kho** | Chỉ hỏi điều bắt buộc; cái gì hệ thống tự biết thì tự điền. Việc hằng ngày ít thao tác. |
| G4 | **Minh bạch, có dấu vết** | Chứng từ đã xác nhận là khóa; ngoại lệ phải có lý do + PIN quản lý + nhật ký. |
| G5 | **An toàn, không gián đoạn** | Chạy offline, dữ liệu của xưởng, mã hóa theo máy, tự sao lưu; lỗi bất ngờ không làm tắt phần mềm, không mất dữ liệu. |

## Phần 3. Đối tượng và đơn vị số liệu

| Đối tượng | Định nghĩa | Quy tắc |
|---|---|---|
| Khách hàng | Chủ của NPL và đơn hàng | Đã phát sinh dữ liệu thì chỉ ngừng sử dụng, không xóa |
| NPL | Nguyên phụ liệu **của một khách hàng** | Mã duy nhất toàn hệ thống; ĐVT tồn cố định; có thể nhập theo đơn vị phụ (vd. kg → m, hệ số theo lô) |
| Lưới size | Danh sách size (size chữ hoặc vóc/chiều cao) | Không quy đổi size trong hệ thống; đã dùng thì chỉ thêm size mới |
| Mã hàng | Sản phẩm của khách, dùng một lưới size | Một mã hàng có nhiều chủng loại |
| Chủng loại | Thành phần của một bộ (áo, quần…) với **SL / bộ** | |
| BOM | Định mức NPL: loại **Tổ cắt / Sản xuất / Đóng gói**; khai **theo chủng loại** hoặc **theo bộ** | Mỗi lần sửa = phiên bản mới; đơn chụp phiên bản mới nhất lúc lập (snapshot); sửa BOM thì hỏi áp dụng cho đơn đang mở |
| Đơn hàng | Số bộ theo size; có thể đặt **số chiếc riêng theo chủng loại** | Đơn = trần cấp phát và nhập thành phẩm |
| Nơi nhận / nơi xuất | Kho, tổ cắt, chuyền may, tổ hoàn thiện, xưởng gia công | Sổ cân đối NPL tính riêng từng nơi nhận |

**Đơn vị phải luôn ghi rõ trên màn hình và phiếu:**
- **Sản phẩm (chiếc)** = số lượng của một chủng loại. Tổng sản phẩm của size = cộng mọi chủng loại.
- **Bộ đồng bộ** = số bộ ghép đủ các chủng loại (min chiếc ÷ SL/bộ). Dùng cho BOM theo bộ, đóng thùng, giao hàng.
- **ĐVT NPL** (m, cái, cuộn, kg…). NPL đếm được (cái, cuộn) đề xuất làm tròn lên số nguyên.
- Không bao giờ hiện một con số "Cộng" mà người đọc phải đoán là bộ hay sản phẩm.

## Phần 4. Quy trình vận hành (luồng nghiệp vụ)

Mỗi bước ghi: **Ai làm · Người dùng nhập gì · Phần mềm tự làm · Chặn / ngoại lệ · Chứng từ · Số liệu kiểm soát.**

### B0. Thiết lập (một lần cho mỗi mã hàng)
- **Bản Quản trị (nhà cung cấp)** khai báo khách hàng, NPL, lưới size, mã hàng, chủng loại, BOM → xuất **gói cấu hình** ký số, cấp riêng cho **mã máy** của xưởng.
- **Bản Khách hàng (xưởng)** chỉ **cài gói cấu hình**; khai báo nơi xuất / nơi nhận, thông tin đơn vị, người vận hành, thư mục lưu tài liệu.
- Kiểm soát: gói không đúng máy hoặc dữ liệu chép sang máy khác → **CHỈ XEM** (vẫn xem, in, xuất file, sao lưu được).

### B1. Nhận đơn hàng
- Người dùng: chọn mã hàng, số đơn, ngày đặt, hạn giao; gõ **số bộ theo size** (lưới ma trận); khi khách đặt lệch thì bật "số lượng khác nhau theo chủng loại" và gõ số chiếc riêng. Có thể nhập đơn hàng loạt từ Excel; chia **lịch giao theo đợt**.
- Phần mềm: chụp BOM mới nhất vào đơn; tính nhu cầu NPL; hiện **tổng sản phẩm theo size, theo chủng loại, cả đơn** và số bộ đồng bộ.
- Chặn: thiếu BOM / thiếu định mức ở size của đơn → báo "CHƯA ĐỦ DỮ LIỆU" đúng NPL / size, hỏi lại khi lưu.
- Sửa đơn: màn Điều chỉnh đơn, bắt buộc lý do, xem trước chênh lệch nhu cầu NPL; có lịch sử.

### B2. Kiểm tra đáp ứng (trước khi lên chuyền)
- Phần mềm tự tính cho từng đơn: nhu cầu, đã cấp, tồn khả dụng (tồn − phần giữ cho đơn khác), **thiếu mã nào, bao nhiêu**, **may được tối đa bao nhiêu bộ** và mã NPL giới hạn.
- Đầu ra: cảnh báo trên Việc cần làm; phiếu "Nạp phần đang thiếu" để báo khách.

### B3. Nhận NPL của khách (phiếu nhập)
- Người dùng: chọn khách hàng → danh sách NPL của khách hiện sẵn, **chỉ gõ số lượng**; số hóa đơn của khách (tùy chọn); đổi đơn vị nhập (kg → m) theo lô.
- Phần mềm: bên giao = khách hàng, bên nhận = kho mặc định; xác nhận thì tăng tồn; in phiếu nhập.
- Chặn: một phiếu chỉ NPL của một khách; không nhập âm.

### B4. Cấp phát cho tổ (cắt / may / đóng gói)
- Người dùng: chọn **nơi nhận** → tích **loại BOM** → nhập **số sản phẩm theo ô chủng loại × size** (ô trống = không cấp) → **Cấp ngay** (hoặc Lập phiếu nháp để sửa thực cấp).
- Phần mềm tự làm:
  - tự tích lại loại BOM và tự điền **phần còn lại** cho các chủng loại nơi đó nhận lần trước;
  - mỗi ô hiện "còn X" = đơn − đã cấp − đang nháp;
  - tính nhu cầu NPL theo BOM, **trừ phần dư / cộng phần thiếu** của chính nơi nhận đó ở phiếu trước → **đề xuất**; thực cấp = đề xuất (sửa được ở phiếu nháp);
  - in **phiếu xuất kho** (khung số lượng chủng loại × size) và **phiếu cắt theo vị trí** (cắt NPL nào, dài bao nhiêu, mấy đoạn, cho size nào).
- Chặn / ngoại lệ:
  - ô vượt phần còn lại của đơn → **lý do + PIN**;
  - chủng loại thiếu BOM bắt buộc (Sản xuất) → không nhập được ô đó, báo rõ;
  - thực cấp vượt tồn khả dụng → không xác nhận được (giữ phiếu nháp);
  - mỗi nơi nhận tối đa một phiếu nháp.
- Số liệu kiểm soát: lũy kế đã cấp mỗi loại BOM × chủng loại × size ≤ đơn; sổ cân đối của nơi nhận.

### B5. Theo dõi và cân đối tổ
- Phần mềm: mỗi nơi nhận, mỗi đơn, mỗi NPL: nhận, nhu cầu theo số đã cấp, **dư / thiếu**; cảnh báo hao hụt vượt định mức.
- Người dùng xử lý bằng một nút: **Trả NPL dư** về kho · **Bù thiếu** · **Cấp thêm ngoài định mức** (hỏng, mất, lỗi NPL – lý do + PIN) · **Điều chuyển NPL dư** sang đơn khác cùng khách · **Cấp NPL thay thế** (khi thiếu NPL gốc).
- Quy tắc: số dư của nơi nhận này **không bao giờ** tự bù cho nơi nhận khác.
- **Thu hồi việc về kho** (vd. đã giao gia công, nay thu hồi để chuyền nội bộ làm): đi qua kho bằng chứng từ, không chuyển thẳng tổ → tổ.
  1. Phiếu thu hồi: chọn nơi trả → gõ số sản phẩm CHƯA LÀM theo ô chủng loại × size → lý do. Phần mềm điền sẵn NPL phải trả theo định mức; thủ kho sửa theo thực trả.
  2. Xác nhận: NPL vào tồn; số đã cấp của nơi đó giảm (đơn có lại phần đó để cấp); nhu cầu trong sổ cân đối của nơi đó giảm theo. Trả chưa đủ NPL → nơi đó còn **dư** phải trả tiếp.
  3. Cấp lại cho chuyền nội bộ bằng phiếu cấp phát bình thường.
  - Chặn: thu hồi vượt số đã cấp cho nơi đó, hoặc phần đã nộp thành phẩm; thiếu lý do. Hủy phiếu thu hồi = phiếu đảo; muốn hủy phiếu cấp gốc thì hủy phiếu thu hồi trước.

### B6. Kho thành phẩm
1. **Nhập thành phẩm**: theo nơi giao (tổ đã nhận NPL) × chủng loại × size, số chiếc nguyên. Mỗi ô hiện số còn phải nộp theo NPL đã cấp.
   Nhập vượt số NPL đã cấp, hoặc từ nơi chưa nhận NPL của đơn (nguồn khác): **cho nhập kèm lý do** (+ PIN quản lý, nhật ký) – chủ dự án chốt 12/2026.
2. **Tồn đồng bộ** theo size = bộ ghép đủ chủng loại; size lệch hiện "chờ chủng loại …".
3. **Đóng thùng / kiện**: khai báo dãy số thùng + size + số bộ/thùng (bảng đóng theo size, tự đánh số tiếp) → in **checklist đóng gói** cho bộ phận đóng gói (tem thùng in theo mẫu của khách, ngoài phần mềm) → **xác nhận đã đóng**. Chặn: đóng vượt khai báo, sai quy cách, không đủ tồn đồng bộ; thiếu NPL đóng gói → lý do + PIN.
4. **Xuất cho khách**: gõ dãy số thùng; tự trừ đợt giao sớm nhất còn thiếu; in phiếu xuất (tiếng Việt / tiếng Nga) và **packing list**. Xuất lẻ bộ chưa đóng thùng → lý do + PIN.
5. Hàng lỗi, hàng khách trả về: **xử lý ngoài phần mềm** (chủ dự án chốt).

### B7. Quyết toán và đóng đơn
- Phần mềm: theo nơi nhận × NPL: nhận, dùng (theo định mức × số đã cấp), hao hụt, cấp thêm ngoài định mức, trả, còn dư / thiếu; tiến độ cấp theo size.
- Chặn: còn NPL dư ở tổ → không đóng; còn thiếu NPL hoặc chưa cấp hết số lượng đơn → phải xác nhận; kho thành phẩm còn hàng chưa xuất → lý do + PIN.
- Đầu ra: báo cáo quyết toán Excel / PDF để đối chiếu với khách.

### B8. Việc định kỳ
- **Mở máy = Việc cần làm**: Cần làm ngay / Đang dở dang / Cần lưu ý (thiếu NPL, quá hạn giao, phiếu nháp treo, chưa sao lưu…).
- Báo cáo ngày; kiểm kê (phiếu đếm, điều chỉnh tồn có lý do); khóa sổ theo kỳ (số liệu kỳ đã khóa không đổi); tự kiểm tra toàn vẹn số liệu khi mở máy; sao lưu tự động + ra USB / ổ mạng.

## Phần 5. Quy tắc nghiệp vụ cứng (không đổi khi chưa có quyết định của chủ dự án)

| # | Quy tắc |
|---|---|
| R1 | Đơn hàng là trần: lũy kế cấp (đã xác nhận + nháp) mỗi loại BOM × chủng loại × size ≤ số lượng đơn; vượt cần lý do + PIN. |
| R2 | Không xuất âm kho. Tồn khả dụng = tồn thực tế − phần giữ cho đơn khác (phiếu nháp giữ chỗ). |
| R3 | Chứng từ đã xác nhận là khóa; sửa = hủy bằng phiếu đảo (lý do + PIN), có lịch sử. |
| R4 | Sổ cân đối NPL tính theo **đơn × nơi nhận × mã NPL**; không bù chéo giữa nơi nhận. |
| R5 | NPL của khách nào chỉ dùng cho đơn của khách đó; dùng chéo phải qua phiếu chuyển NPL giữa khách hàng. |
| R6 | Đơn mới luôn dùng BOM mới nhất (kể cả khi ghi lùi ngày đặt). Sửa BOM thì phần mềm hỏi áp dụng cho các đơn đang mở; đơn chưa áp dụng phải có cảnh báo trên màn của đơn. Áp dụng: phần chưa cấp và phiếu nháp tính lại, phiếu đã xác nhận giữ nguyên (mục 84). |
| R7 | Không quy đổi size trong hệ thống. |
| R8 | Thiếu định mức không bao giờ âm thầm tính 0: báo "CHƯA ĐỦ DỮ LIỆU" đúng NPL / size; không lập phiếu cấp khi chưa biết nhu cầu. |
| R9 | Làm tròn: tổng nhu cầu mỗi mã NPL 2 số lẻ; NPL đếm được đề xuất làm tròn lên, bỏ dư lẻ < 1 khi cân đối. |
| R10 | Thành phẩm nhập về theo số NPL đã cấp cho nơi giao; vượt / nguồn khác: nhập kèm lý do. |
| R13 | Việc đã cấp chỉ chuyển giữa các nơi bằng **thu hồi về kho → cấp lại**; không chuyển thẳng. |
| R11 | Đóng thùng lấy từ tồn đồng bộ; xuất theo thùng / kiện đã đóng. |
| R12 | Mọi thao tác ghi dữ liệu ghi nhật ký thay đổi (thời điểm, đối tượng, trước, sau, lý do). |

## Phần 6. Ngoại lệ có kiểm soát (danh mục đóng)

Chỉ những ngoại lệ sau được phép, **mỗi cái đều phải lý do + PIN quản lý + nhật ký**; thêm ngoại lệ mới phải chủ dự án duyệt:
cấp vượt số lượng đơn (theo ô) · cấp thêm ngoài định mức (hỏng, mất, lỗi NPL) · hủy phiếu đã xác nhận · thiếu NPL đóng gói khi đóng thùng · bỏ xác nhận đóng thùng · xuất lẻ bộ chưa đóng thùng · đóng đơn khi kho thành phẩm còn hàng · hủy phiếu nhập / xuất thành phẩm · chuyển NPL giữa khách hàng · nhập thành phẩm vượt số NPL đã cấp / từ nguồn khác · thu hồi việc về kho (lý do).

## Phần 7. Nguyên tắc giao diện

1. **Mở máy là thấy việc cần làm**, cảnh báo đỏ / vàng trước; bấm cảnh báo mới ra chi tiết và nút xử lý.
2. **Cảnh báo thay cho bảng số.** Không bắt thủ kho tự dò bảng để tìm vấn đề. Bảng chỉ để xem chi tiết khi cần. Áp dụng **linh hoạt**: chỗ cần minh bạch số liệu (chi tiết đơn, tiến độ theo ô, phiếu in) được có bảng.
3. **Theo luồng công việc**: menu và dải quy trình theo thứ tự Nhận NPL → Cấp phát → Nhập thành phẩm → Đóng thùng → Xuất hàng.
4. **Một màn hình, một việc**; chỉ ô bắt buộc; tự điền những gì đã biết (khách hàng từ đơn, nơi nhận mặc định, phần còn lại, hồ sơ tổ).
5. **Số lượng luôn rõ đơn vị và có tổng**: lưới chủng loại × size có tổng theo size, theo chủng loại, cả đơn; số bộ đồng bộ dòng riêng.
6. **Phiếu in đủ để giao nhận**: thông tin đơn vị, khách hàng, đơn, nơi xuất / nhận, khung số lượng riêng (chủng loại × size + tổng), bảng NPL, chữ ký thống nhất, đánh dấu số lần in.
7. Chuyên nghiệp, gọn: tiếng Việt; số căn phải; không chữ bị cắt; điều khiển cùng hàng cùng chiều cao; màu thương hiệu (Denim & Chalk); nút khóa khi đang xử lý.

## Phần 8. Không làm (trừ khi chủ dự án yêu cầu)

- Không thêm trường, bước, màn hình, báo cáo "cho đầy đủ" vào luồng hằng ngày.
- Không biểu đồ, báo cáo trang trí không trả lời được nỗi đau ở Phần 1.
- Không bản online, nhiều người dùng, phân quyền, quy trình duyệt nhiều cấp; không theo dõi giá trị tiền.
- Không in tem thùng (theo mẫu của khách); không quản lý vị trí kệ.
- Website không công khai giá, không lộ cách làm cốt lõi.

## Phần 9. Ba bản phần mềm

| Bản | Dùng cho | Khác biệt |
|---|---|---|
| Quản trị | Nhà cung cấp | Khai báo danh mục, BOM; xuất gói cấu hình, gói tính năng (ký số). Không giao cho khách. |
| Khách hàng | Xưởng may | Cài gói; vận hành kho NPL + thành phẩm; mã hóa dữ liệu theo máy; gói tính năng Core / Kho NPL / Kho TP. |
| Lite | Xưởng chỉ cần kho thành phẩm | Tự khai báo danh mục; nhập thành phẩm theo số lượng đơn (vượt đơn: lý do + PIN); không kho NPL. |

## Phần 10. Nguyên tắc làm việc của Claude

### 10.1 Vai trò
- **Chủ dự án** quyết định làm gì, vì sao, cho ai; duyệt kết quả.
- **Claude** là kỹ sư thực thi: đề xuất cách làm, viết mã, kiểm thử, chạy thử như thủ kho, báo cáo trung thực. **Claude không ra quyết định sản phẩm.**

### 10.2 Quy trình cho mỗi yêu cầu
1. **Đọc** tài liệu này + quyết định đã chốt liên quan.
2. **Tự trả lời 5 câu** trước khi làm:
   1. Giải quyết nỗi đau nào ở Phần 1?
   2. Người dùng có phải nhập thêm gì không? Hệ thống tự biết được không?
   3. Số thao tác tăng hay giảm?
   4. Con số có khớp mọi màn hình / báo cáo không?
   5. Chủ dự án đã yêu cầu hoặc đồng ý chưa?
   Câu 1 không trả lời được, hoặc câu 5 là "chưa" → **chỉ đề xuất, không làm**.
3. **Yêu cầu chưa rõ hoặc có nhiều cách hiểu → hỏi một câu ngắn**, không tự chọn cách hiểu rộng nhất. Câu hỏi chưa được trả lời thì không tự quyết; hỏi lại.
4. **Đề xuất**: tối đa 10 dòng, **một khuyến nghị**, nêu rõ ảnh hưởng tới thao tác và số liệu; kèm ảnh minh họa khi đổi giao diện.
5. **Làm**: sửa lỗi → viết test tái hiện trước (mã cũ phải không đạt) → sửa → tìm cùng loại lỗi trên toàn hệ thống.
6. **Kiểm tra**: test Core + Data, UiSmoke, UiTrial, **tự xem ảnh chụp**; trước khi đóng gói chạy `tools/kiem_tra_phat_hanh.sh` đạt tất cả.
7. **Báo cáo**: đã làm gì → kết quả kiểm tra (đạt / không đạt / chưa kiểm) → điểm cần chủ dự án quyết. Ngắn, không quảng cáo.

### 10.3 Quyền hạn

| Được tự làm | Phải hỏi trước | Không được làm |
|---|---|---|
| Sửa lỗi rõ ràng (sai số liệu, lỗi hiển thị, lỗi chặn thao tác) kèm test | Thay đổi quy trình nghiệp vụ, quy tắc ở Phần 5, ngoại lệ ở Phần 6 | **Đóng gói bộ cài khi chủ dự án chưa nói rõ "đóng gói"** |
| Viết, sửa test và công cụ kiểm thử | Thêm / bỏ trường, màn hình, menu, báo cáo, nút | Tự đảo một quyết định đã chốt |
| Dọn code, tối ưu không đổi hành vi | Đổi giao diện tổng thể, màu, thương hiệu | Tạo pull request, đẩy nhánh khác khi chưa được yêu cầu |
| Chạy thử, chụp ảnh, viết báo cáo kiểm thử | Phần online / VPS, website | Đưa dữ liệu thật của khách, khóa ký riêng, thông tin cá nhân vào repo |

### 10.4 Khi chủ dự án phê bình
Dừng lại · đối chiếu tài liệu này · tìm nguyên nhân gốc · nói rõ sai ở đâu · sửa tận gốc · không chống chế, không làm thêm để bù.

## Phần 11. Thước đo chất lượng (đo được, kiểm mỗi lần phát hành)

Thước đo là để phát hiện thụt lùi, không phải trần cứng: luôn chọn **giải pháp hợp lý nhất cho vận hành thực tế của xưởng may**; một tình huống thật cần thêm một bước thì được thêm, miễn nói rõ và việc hằng ngày không chậm đi.

| Thước đo | Hiện tại (2.24.0) | Mục tiêu |
|---|---|---|
| Đơn thường ngày (lập đơn, nhập NPL, cấp 4 tổ, đóng đơn) | 25 thao tác | ≤ 25, không tăng |
| Cấp cho một tổ đã có hồ sơ | 2 thao tác (chọn tổ → Cấp ngay) | 2 |
| Số liệu khớp giữa màn hình / báo cáo | AuditRun 122/122, Perf check 0 sai | 0 sai |
| Nâng cấp từ dữ liệu các bản cũ | 20 mức cấu trúc × 2 bản đạt | Đạt hết |
| Lỗi bất ngờ khi dùng | Nhật ký lỗi trống trong kiểm thử; lỗi không làm tắt phần mềm | Trống |

## Phần 12. Các điểm đã chốt (12/2026)

1. Nhập thành phẩm vượt số NPL đã cấp / từ nguồn khác: **cho nhập kèm lý do**.
2. Chuyển / trả việc giữa tổ: **có**, qua kho bằng phiếu thu hồi (nhất là việc đã giao gia công, sau thu hồi cho chuyền nội bộ).
3. Hàng lỗi, hàng khách trả về: **xử lý ngoài phần mềm**.
4. Nguyên tắc giao diện: **áp dụng linh hoạt**.
5. Thước đo: **dùng giải pháp hợp lý nhất cho quy trình vận hành trong xưởng may**.
