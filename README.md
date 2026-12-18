# outBlock

Bản dựng lại cơ chế chính của **Block Out! – Color Sort** (Grand Games), làm bằng Unity: kéo các khối màu trên lưới để đưa chúng ra cửa cùng màu.

## 1. Bạn chọn game nào, và vì sao?

Mình chọn **Block Out! – Color Sort**. Trong 3 game của đề, đây là game mình thấy hay nhất:

- **Cảm giác điều khiển thỏa mãn.** Mỗi lần kéo thả, người chơi thấy rõ chính mình đang làm bàn chơi thay đổi.
- **Tự do nhưng có thể đi vào đường cùng.** Khối kéo đi đâu cũng được, nhưng một nước sai có thể chặn đường các khối khác. Cái khó của game đến từ chính sự tự do đó.
- **Nhiều hướng phát triển.** Luật gốc đơn giản (khối, tường, cửa), nên dễ thêm cơ chế mới như khóa, chồng lớp, che màu, chìa khóa mà không phải đổi luật gốc.

## 2. Bạn làm được gì, chưa làm được gì?

### Đã làm được

**Core loop**
1. Người chơi kéo khối trên lưới. Khối trượt từng ô, chỉ vào được ô trống, bị tường và các khối khác chặn lại.
2. Một khối thoát ra khi chạm vào cửa cùng màu, toàn bộ thân khối nằm vừa trong cửa và đường ra phía trước không bị chặn.
3. Dọn hết các khối có cửa thì **thắng**, tiến độ được lưu và chuyển sang màn tiếp theo. Sau màn cuối, game quay lại màn 1.
4. Mỗi màn có **giới hạn thời gian**. Hết giờ thì **thua**: không kéo được nữa và hiện nút Try Again để chơi lại màn đó.

**Cơ chế thêm:** Lock (khối chỉ mở sau khi N khối khác đã thoát), Stack (khối nhiều lớp màu, mỗi lần đẩy vào cửa bóc một lớp), Cover (khối bị che màu, không kéo được cho tới khi lộ ra), cửa khóa và Key.

**Dữ liệu màn tách khỏi code:** mỗi màn là một `LevelSO` (ScriptableObject) trong `Assets/Levels/`, được tải qua Addressables label `Level` và sắp theo `levelNumber`. Thêm màn mới chỉ cần thêm một asset, không phải sửa code. Hiện game có 8 màn; 5 màn đầu là phần nộp bài.

**Công cụ cho designer** (làm cùng AI, xem nhật ký dùng AI):
- **Level Editor:** custom inspector cho `LevelSO`, vẽ ô, khối, tường, cửa bằng chuột, thêm tính năng cho từng khối. Nút **Validate** kiểm tra luật (khóa không bao giờ mở, chìa thiếu hoặc trùng, deadlock thứ tự thoát), sau đó chạy solver để xác nhận màn giải được.
- **Level Evaluator:** solver duyệt mọi trạng thái đi tới được, tìm **số nước tối thiểu**, phân loại từng nước trong lời giải (bắt buộc, hiển nhiên, cần quyết định, ngược trực giác) rồi tính ra điểm độ khó.
- **Level Generator** (`Tools > Generate Levels`): sinh màn theo điểm độ khó mục tiêu, bằng cách sửa dần từ bàn tốt nhất (dời, đổi hình, thêm hoặc bớt khối, dời tường và cửa, đổi màu) cho tới khi gần điểm mục tiêu.

### Chưa làm được

- **Đồ họa:** khối, sàn và cửa vẫn chỉ là khối màu cơ bản.
- **Âm thanh:** chưa có. Đây là phần thiếu rõ nhất về cảm giác chơi.
- **Level Generator còn hạn chế:** chậm trên bàn lớn hoặc nhiều khối 1x1 (solver chạm giới hạn 2.000.000 trạng thái), và màn sinh ra vẫn phải chỉnh tay.
- **Solver chép lại luật của game:** `SolverLevel` viết lại luật của `BoardState`, `BlockDragController` và các tính năng. Mỗi lần đổi luật phải sửa cả hai chỗ, nếu không solver và game sẽ lệch nhau. Chưa có test tự động để bắt lỗi này.

## 3. Màn 5 khó hơn màn 1 ở chỗ nào? Bạn tăng độ khó bằng cách nào?

Màn 1 chỉ dạy một việc: kéo khối ra cửa cùng màu. Màn 5 buộc người chơi tính trước thứ tự thoát của các khối, trong khi bị giới hạn thời gian.

| Màn | Lưới | Khối | Tường | Thời gian | Điều mới phải học |
| --- | --- | --- | --- | --- | --- |
| 1 | 6x6 | 4 | 1 | 300 s | Kéo khối, khối thoát qua cửa cùng màu |
| 2 | 6x6 | 6 | 4 | 300 s | Khối chặn đường nhau, phải dọn đường trước |
| 3 | 7x6 | 6 | 4 | 300 s | Lock: khối chỉ mở sau khi 2 khối khác thoát |
| 4 | 7x7 | 7 | 4 | 100 s | Bàn đông hơn, áp lực thời gian |
| 5 | 6x6 | 5 | 4 | 90 s | Kết hợp: Lock cần 3 khối thoát, chuỗi chặn đường, ít thời gian |

Độ khó tăng bằng ba cách:

- **Cần nhiều nước đi hơn để giải.**
- **Chuỗi phụ thuộc (dependency chain):** một khối bị khối khác chặn, khối đó lại bị khối thứ ba chặn. Người chơi phải tìm đúng thứ tự gỡ, đi sai là vào đường cùng.
- **Mỗi màn thêm đúng một điều mới:** tường, rồi Lock, rồi thời gian, rồi kết hợp tất cả ở màn 5.

Độ khó được kiểm bằng số liệu chứ không chỉ cảm tính: mỗi màn đều qua Validate (có lời giải) và được Level Evaluator chấm điểm. Điểm độ khó phải tăng dần qua từng màn.

## 4. Nếu có thêm 1 tuần, bạn làm gì trước tiên?

Mình sẽ chia tuần thành các việc theo ngày, ưu tiên những gì người chơi cảm nhận được ngay:

| Ngày | Việc | Xong khi |
| --- | --- | --- |
| 1–2 | Visual cho khối, sàn, cửa: viền và bóng cho khối, cửa có hướng rõ ràng, hiệu ứng khi khối thoát | Nhìn vào biết ngay khối nào đi được cửa nào |
| 3–4 | Âm thanh: nhấc khối, va tường, thoát cửa, mở Lock, thắng và thua, nhạc nền | Mỗi hành động đều có âm thanh phản hồi; không có âm thanh, game có cảm giác vô hồn |
| 5–7 | Cải thiện Level Generator: tách luật lõi dùng chung cho game và solver, thêm test chạy lại lời giải của solver trong game, tăng tốc solver cho bàn lớn | Sinh được một loạt màn dùng ngay, không phải chỉnh tay |
