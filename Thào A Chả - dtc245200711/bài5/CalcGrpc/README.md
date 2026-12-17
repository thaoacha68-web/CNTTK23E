# Bài 5 – gRPC

Tài liệu bài giảng yêu cầu hai phần thực hành: `CalcGrpc` (bốn phép tính, lỗi, deadline/hủy và server streaming) và EduSubmit (REST gateway cổng 5000 gọi dịch vụ chấm gRPC cổng 5101). Mã hiện thực nằm trong `src/`; hợp đồng gRPC là nguồn tạo mã cho cả client và server.

## Chạy CalcGrpc

Mở hai terminal tại thư mục `CalcGrpc`:

```powershell
dotnet run --project src/CalcGrpcService --urls http://localhost:5200
dotnet run --project src/CalcGrpcClient -- http://localhost:5200
```

Client in kết quả Add, Subtract, Multiply, Divide; `InvalidArgument` khi chia 0; các ca deadline/hủy; và 10 dòng bảng cửu chương qua server streaming. Dịch vụ không TLS buộc Kestrel dùng HTTP/2.

## Chạy EduSubmit

Mở ba terminal tại thư mục `CalcGrpc`:

```powershell
dotnet run --project src/Grading.GrpcService --urls http://localhost:5101
dotnet run --project src/Submission.GrpcApi --urls http://localhost:5000
dotnet run --project src/Submission.GrpcClient -- http://localhost:5101 http://localhost:5000
```

`Submission.GrpcApi` nhận JSON, kiểm tra trường bắt buộc, tạo submission id tăng dần từ 1001, gọi `GradeSubmission` với deadline 3 giây và truyền `RequestAborted`; lỗi dịch vụ nội bộ thành 503, hết hạn thành 504. `Grading.GrpcService` chấm theo độ dài sau Trim: từ 80 ký tự 10 điểm, từ 40 là 8, từ 12 là 6, còn lại 3. Dữ liệu lịch sử lưu trong bộ nhớ, mất khi khởi động lại.

Các ca REST ở [requests.http](requests.http). BT1 có RPC `GetSubmissionHistory` đúng tên và field number theo đề; REST gateway cũng mở `GET /api/submissions/history/{studentId}`. BT2 `WatchSubmissions` là server streaming, chỉ gửi bài của SV đã đăng ký; client mẫu nghe 2 giây rồi đóng stream theo deadline. BT3 có `POST /api/grading` (logic chấm đồng nhất) và console client đo 100 lần REST/gRPC. `notification.proto` minh họa BT4: unary gửi để nhận ID xác nhận, server streaming để theo dõi nhiều thông báo.

## Thiết kế gRPC – 5 câu hỏi

1. **Ranh giới:** trình duyệt/REST client chỉ gọi `Submission.GrpcApi`; API này gọi dịch vụ nội bộ `Grading.GrpcService` và cần điểm ngay, nên dùng unary RPC.
2. **Thủ tục:** `GradeSubmission` chấm một bài; `GetSubmissionHistory` lấy lịch sử; `WatchSubmissions` đẩy các kết quả mới qua server stream.
3. **Thông điệp:** `.proto` định nghĩa kiểu vào/ra cùng số thứ tự. Không đổi hoặc tái sử dụng số field đã phát hành; thêm field bằng số mới.
4. **Lỗi/thời gian:** dữ liệu sai nhận 400 ở biên hoặc `InvalidArgument` gRPC; dịch vụ dừng nhận 503; deadline 3 giây thành 504; hủy request được truyền tới lời gọi gRPC.
5. **Kết nối/hợp đồng:** `grading.proto` chỉ có một bản ở project server, hai caller sinh client bằng `GrpcServices="Client"`, server sinh base class bằng `GrpcServices="Server"`; `GradingUrl` lấy từ cấu hình.

## Vì sao mỗi phía khai báo khác nhau?

`GrpcServices="Server"` sinh `GradingServiceBase` để service kế thừa; `GrpcServices="Client"` sinh `GradingServiceClient` để gọi. Web API vẫn là gRPC client vì nó nhận REST ở ngoài và gọi gRPC phía trong. HTTP/2 được cấu hình riêng cho Kestrel ở cổng 5101.

## JSON và Protobuf

Với payload mẫu trong console client, số byte JSON là UTF-8 của JSON request; Protobuf là `CalculateSize()` cộng 5 byte gRPC envelope (flag + độ dài). Đây là kích thước payload, **không** phải tổng byte trên socket; header HTTP/2, metadata, framing và response không nằm trong số này. Kích thước thực phụ thuộc payload, và Protobuf thường nhỏ hơn vì không gửi tên trường. Phép benchmark 100 lần in thời gian quan sát được tại máy chạy; không cam kết gRPC nhanh hơn trên localhost, vì kết nối/HTTP overhead và tải máy có thể lấn át chi phí JSON. Chạy lặp lại và ghi số đo thực tế vào đây trước khi nộp.

| Phép đo | REST/JSON | gRPC/Protobuf | Ghi chú |
|---|---:|---:|---|
| 1 request | client in ra | client in ra | Payload, gồm envelope gRPC 5 byte; không gồm HTTP headers |
| 100 lần | client in ms | client in ms | Thời gian thay đổi theo máy và tải; so cùng máy, cùng bài |

## Biên ngoài và nội bộ

REST/JSON ở cổng 5000 dành cho trình duyệt và công cụ thông dụng; dịch vụ gRPC/Protobuf ở cổng 5101 dành cho giao tiếp nội bộ có hợp đồng kiểu chặt và streaming. Trình duyệt không gọi trực tiếp endpoint gRPC này; gateway giữ ranh giới và chuyển định dạng.

## Bảng phá thử

Kết quả dưới đây mô tả hành vi dự kiến từ cấu hình và mã; cần chạy các ca để ghi nhận kết quả máy thật trước khi nộp.

| Thao tác | Dự đoán | Kết quả theo mã hiện tại | Giải thích |
|---|---|---|---|
| Dừng Grading rồi POST bài | API không lộ 500 | 503 | Gateway bắt `RpcException` (`Unavailable`) |
| Gửi request thiếu `answerText` | REST từ chối dữ liệu | 400 | Kiểm tra nullable trước khi tạo message Protobuf |
| Mở `http://localhost:5101` ở trình duyệt | Không hiện trang web bình thường | HTTP/1.x bị từ chối (HTTP/2 only) | Endpoint chỉ phục vụ gRPC qua HTTP/2 |
| Xóa cấu hình Kestrel `Http2` | Client gRPC không gọi được dịch vụ không TLS | Lỗi HTTP/1.1 required/handshake | gRPC yêu cầu HTTP/2 |
| Gọi `GetSubmissionHistory` với student_id rỗng | Giao thức báo dữ liệu sai | `InvalidArgument` | Service kiểm tra và ném `RpcException` |

## Kiểm tra build và giới hạn nộp bài

Build cả hai solution:

```powershell
dotnet build CalcGrpc.slnx
dotnet build GrpcSubmissionSystem.slnx
```

Thư mục làm việc hiện chưa có Git repository, vì vậy chưa thể có tám commit theo bước hoặc PR. Khi đặt trong repository lớp, tạo commit riêng theo từng bước E1–E8, xác nhận `bin/` và `obj/` không được commit, rồi bổ sung MSSV/họ tên vào tiêu đề PR.
