# Bai 6 - Hang doi RabbitMQ va Worker Service

Bai lam theo bai giang `Bai6_Hang-doi-RabbitMQ-Worker_Bai-giang.pdf`. Gồm hai solution .NET 10: demo ky thuat tong quat `TaskQueueDemo` va ung dung `AsyncQueueSubmissionSystem` (EduSubmit). RabbitMQ.Client duoc ghim o ban 7.2.2.

## Kien truc va luong

```mermaid
sequenceDiagram
    actor SV as Sinh vien
    participant API as Submission.Api :5000
    participant RMQ as RabbitMQ :5672
    participant W as Grading.Worker
    SV->>API: POST /api/submissions
    API->>API: Kiem tra du lieu, cap submissionId
    API->>RMQ: Publish JSON persistent vao edusubmit.grading.jobs
    API-->>SV: 202 Accepted + statusUrl
    RMQ->>W: Deliver cho mot worker dang ranh
    W->>W: Cham bai (gia lap 2 giay)
    W->>RMQ: BasicAck sau khi cham xong
    SV->>API: GET statusUrl
    API-->>SV: 200 Processing (phan hoi ket qua chua duoc noi trong bai giang)
```

API khong cho ket qua cham bai. `202 Accepted` xac nhan broker da nhan viec, khong co nghia viec cham xong hay nhanh hon. GET hien tra `Processing`: bai giang chu y khong trien khai vong phan hoi worker -> API. Trang thai va submission ID cua demo duoc luu trong RAM, se mat khi restart API.

## Chay tren Windows

Can .NET 10 SDK va Docker Desktop. Tu thu muc nay:

1. `docker compose up -d` (RabbitMQ AMQP `localhost:5672`, giao dien `http://localhost:15672`, `guest` / `guest`). Tat: `docker compose down`.
2. Terminal 1: `dotnet run --project AsyncQueueSubmissionSystem/src/Submission.Api` (HTTP `localhost:5000`).
3. Terminal 2: `dotnet run --project AsyncQueueSubmissionSystem/src/Grading.Worker`.
4. Gui cac request trong `AsyncQueueSubmissionSystem/requests.http` bang REST Client hoac curl.
5. RabbitMQ Management > Queues > `edusubmit.grading.jobs`: Ready la message dang cho, Unacked la message worker dang xu ly va chua ack.

Cau hinh broker: `RabbitMq__HostName=ten-may` (bien moi truong). Chay 3 worker: mo ba terminal voi `WORKER_NAME=W1`, `W2`, `W3` roi chay cung lenh worker. Moi worker co prefetch 1, nen nhan tiep sau khi xu ly xong. Ca 10 bai duoc chia cho cac worker, phan bo cu the thay doi moi lan; ghi log thuc te vao bang duoi khi chay.

| Worker | Submission ID da xu ly | So bai |
|---|---|---:|
| W1 | Dien tu log chay thuc | - |
| W2 | Dien tu log chay thuc | - |
| W3 | Dien tu log chay thuc | - |
| Tong | 10 ID khong trung nhau | 10 |

## Demo TaskQueueDemo

`dotnet run --project TaskQueueDemo/src/MessageSender -- 5 "Cham bai" 3` gui 5 message; `dotnet run --project TaskQueueDemo/src/TaskProcessor` chay worker. Worker dung `BackgroundService`, `autoAck:false`, prefetch 1, durable queue va message persistent. Xu ly thanh cong thi ack; JSON hong nack bo; loi tam thoi nack requeue. Gui `3 gap 3` de xem priority 3 trong log.

## Bai tap cuoi chuong

- **BT1 (bat buoc):** `Priority` nam cuoi request va message, mac dinh 1. API chap nhan 1..3; ngoai mien tra 400. Worker in muc uu tien. Priority o day chi duoc truyen/in log, chua cau hinh RabbitMQ priority queue.
- **BT2:** Chay 3 worker, gui 10 request hop le, doi chieu ID va ten worker trong log. RabbitMQ competing consumers giao moi message cho mot consumer, khong nhan ban. Phan bo khong co dinh; dien bang bang log that.
- **BT3:** Gui mot bai, dat `GRADING_DELAY_SECONDS=10`, doi log `Nhan` va thay Unacked=1, dung dot ngot worker truoc ACK. Broker tra message ve Ready; khoi dong lai worker, log co `GIAO LAI`, sau khi cham xong Ready=0, Unacked=0. ACK thu cong tao giao dam bao at-least-once; neu worker chet sau khi tao tac dong nhung truoc ACK, tac dong co the lap lai.
- **BT4:** Hai loai consumer dung cung queue se chia viec, khong cung nhan mot message; Notification.Worker co the lay mat bai cua Grading.Worker. De ca hai nhan su kien `SubmissionGraded`, Grading.Worker publish vao fanout exchange; moi subscriber co queue durable rieng bind vao exchange. Fanout nhan ban su kien den tung queue, khong dung chung queue.

## Bang pha thu

| Thao tac | Du doan | Ket qua mong doi | Giai thich |
|---|---|---|---|
| POST thieu `answerText` | API tu choi truoc khi publish | 400, queue khong tang | Validate dau vao o producer |
| POST JSON hong `{ abc` | Body parser tu choi | 400, khong co message | Request khong deserialize thanh request |
| Priority = 9 | API tu choi | 400, khong publish | BT1 gioi han mien 1..3 |
| Tat RabbitMQ roi POST | Publish that bai | 503 Broker unavailable | API phu thuoc broker de xac nhan da nhan viec |
| Tat worker sau khi message duoc deliver, truoc ACK | Broker giu Unacked | Ket noi dong thi message ve Ready va duoc giao lai | `autoAck:false`, at-least-once |
| Notification.Worker cung consume grading queue | Consumer tranh nhau message | Moi bai chi den mot trong hai worker | Queue la competing consumers, khong phai pub/sub |

## Gioi han va minh chung

Build va chay that can restore `RabbitMQ.Client` tu NuGet va can broker Docker dang chay. May hien tai khong ket noi duoc `api.nuget.org` (restore tra NU1301), nen minh chua the tao log chay that, anh Ready/Unacked, hay bang chia viec 3 worker. Khong tu dien so lieu chay gia. Sau khi co mang, chay `dotnet restore TaskQueueDemo.slnx` va `dotnet restore AsyncQueueSubmissionSystem.slnx`, sau do build va lam cac thi nghiem de cap nhat README bang minh chung thuc te.

Git va PR la thao tac tren remote/tai khoan lop: thu muc nguon ban dau khong co repository Git, nen cac commit theo buoc va PR chua duoc tao. Dat ten PR theo mau `Bai6 - MSSV - Ho ten` sau khi dua thu muc vao repository cua ban.
