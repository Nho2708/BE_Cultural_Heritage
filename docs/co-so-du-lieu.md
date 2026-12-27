# Cơ sở dữ liệu trong backend

Backend hiện thực CSDL của DiViet bằng EF Core 9 trên SQL Server 2019: **43 bảng** trong 10 nhóm, mô tả ở `docs/so-do/dsvhvn.dbml` và khớp ảnh chụp mô hình
`AppDbContextModelSnapshot.cs`. Lược đồ đầu tiên (27 bảng) tạo bằng migration `KhoiTaoCsdl` ngày 28/09/2026; từ đó mỗi luồng thêm bảng, cột hay ràng buộc bằng một migration mới,
nay là **21 migration**, **52 bảng**. Các mục 3 đến 20 bên dưới ghi từng đợt thay đổi và giữ số liệu của thời điểm đó (mục 3 đối chiếu thiết kế 27 bảng ban đầu); bảng sau giữ số liệu ngày 10/11/2026,
số liệu mới nhất (16/12/2026: 52 bảng, 90 khóa ngoại, 62 CHECK) ở cuối mục 20.

| Mục | Giá trị |
|---|---|
| CSDL phát triển | `sep490_dsvhvn` trên `(localdb)\MSSQLLocalDB`, collation `Vietnamese_CI_AI` (EF Core tạo database với collation của model) |
| Migration | 15 tệp trong `src/DSVHVN.Infrastructure/Persistence/Migrations/`: `KhoiTaoCsdl` (28/09/2026), `ChuanHoaLoaiNguonThamChieu`, `ThemCotTimKiemKhongDauChoDiSan`, `ThemPhanNoiDungBaiHocTheoCap`, `ThemDangCauHoiVaCapPhuHop`, `ThemBanDichVaTomTatDiSan`, `ThemCauTraLoiTungPhan`, `ThemMoHinh3DCuaDiSan`, `ThemRangBuocGoiVaThanhToan`, `ThemKhachThamQuanVaLichSu`, `ThemLuotMoKhoaQuangCao`, `ThemThuyetMinhTaoSan` (20/10/2026), `ThemKiemTungCauVaBaiHocDaXong` (25/10/2026), `ThemBoNhoDemGiongDoc` (25/10/2026), `ThemMaBaiKiemTraLuotMoBaiVaThongBaoHocSinh` (31/10/2026), `ThemThuVienBaiMauVaVietLaiMotPhan` (10/11/2026); `ChuanHoaLoaiNguonThamChieu` chỉ sửa dữ liệu |
| Số liệu (đối chiếu snapshot ngày 10/11/2026) | **43 bảng** · **71 khóa ngoại** (4 Cascade: `password_reset_tokens.user_id` và ba bảng bản dịch của giai đoạn, sự kiện, ảnh; còn lại Restrict) · **55 CHECK** · **16 migration** · **9 bảng xóa mềm** (`deleted_at`: `organizations`, `users`, `classes`, `students`, `heritages`, `heritage_models`, `lessons`, `questions`, `quizzes`) · 10 nhóm bảng |
| Dữ liệu khởi tạo trong migration khởi tạo | 4 vai trò: 1 ADMIN, 2 ORG_ADMIN, 3 TEACHER, 4 STUDENT |
| Dữ liệu nạp lúc khởi động | Gói "Miễn phí"; tài khoản quản trị hệ thống (mật khẩu từ User Secrets); 34 tỉnh/thành và di sản đợt 1 (chỉ Development) |

## 1. Quy ước ánh xạ

| Quy ước | Cách làm trong code |
|---|---|
| Tên | Bảng, cột `snake_case` đúng DBML (đổi tự động từ tên thuộc tính C#); khóa ngoại `fk_{bảng}_{cột}` như khối Ref của DBML; khóa chính `PK_{bảng}` |
| Kiểu | `nvarchar(n)` / `nvarchar(max)`; `datetime2(3)` lưu UTC (đọc ra gắn `Kind=Utc`); `date` cho ngày của gói; `decimal(p,s)` đúng DBML; `tinyint` cho khối lớp; `smallint` cho tháng, ngày của sự kiện |
| NULL / NOT NULL | Đúng DBML cho mọi cột. **32 khóa ngoại bắt buộc về nghiệp vụ là NOT NULL** (DBML ghi `not null` từ 29/09/2026, theo đặc tả mô hình dữ liệu của nhóm). 13 khóa ngoại được NULL ở bản hiện tại (danh sách đầy đủ trong `SqlServerDatabaseTests`; 8 của bản đầu là): `users.organization_id`, `heritages.province_id`, `media.heritage_id`, `media.event_id`, `questions.ai_generation_id`, `questions.reviewed_by`, `attempt_answers.answer_id`, `audit_logs.user_id`. Thuộc tính C# nullable đúng theo cột |
| DEFAULT | Chỉ 8 cột `bit` có DEFAULT như DBML (`must_change_password`, `is_correct` ×2, `shuffle_questions`, `show_answers_after_submit` = 0; `students.is_active`, `plans.is_active`, `payment_providers.is_active` = 1). Ứng dụng luôn gửi giá trị khi thêm dòng. `created_at` không có DEFAULT (DBML không quy định): DbContext tự điền giờ UTC |
| Enum | `nvarchar(20)` + CHECK `CK_{bảng}_{cột}` liệt kê đúng giá trị; EF `HasConversion<string>()`. `roles.code`, `audit_logs.actor_role`, `audit_logs.action` là chuỗi không CHECK |
| CHECK khác | `CK_classes_grade` (khối 1-12), `CK_media_owner` (ảnh thuộc đúng một trong di sản hoặc sự kiện) |
| UNIQUE có lọc | `UX_users_username` WHERE `deleted_at IS NULL`; `UX_users_email` WHERE `email IS NOT NULL AND deleted_at IS NULL`; `UX_lessons_access_code` WHERE `access_code IS NOT NULL`; `UX_payments_provider_txn` (`provider_id`, `provider_transaction_id`) WHERE `provider_transaction_id IS NOT NULL` |
| UNIQUE thường | `roles.code`, `password_reset_tokens.token_hash`, `students.user_id`, `students.student_code`, `provinces.code`, `heritages.slug`, `invoices.invoice_number`, `payment_providers.code`, (`attempts.quiz_id`, `student_id`), (`attempt_answers.attempt_id`, `question_id`). Khai báo `HasFilter(null)` để SQL Server provider không tự thêm bộ lọc `IS NOT NULL` |
| Khóa ngoại | Khóa ngoại `Restrict` (SQL Server: NO ACTION); ngoại lệ là 4 khóa ngoại Cascade: `password_reset_tokens.user_id` và các bản dịch con của giai đoạn, sự kiện, ảnh |
| Chỉ mục thường | EF Core tạo chỉ mục trên cột khóa ngoại (34 chỉ mục) và `IX_audit_logs_created_at` cho màn hình Nhật ký thao tác. DBML không mô tả chỉ mục hiệu năng nên đây là khác biệt kỹ thuật |
| Xóa mềm | 9 bảng có `deleted_at`: `organizations`, `users`, `classes`, `students`, `heritages`, `heritage_models`, `lessons`, `questions`, `quizzes` |
| Nhật ký | `audit_logs` chỉ thêm: DbContext chặn sửa, xóa |

Thực thể theo nhóm: `Domain/Identity` (vai trò, tài khoản, token đặt mật khẩu), `Domain/Organizations`, `Domain/Audit`,
`Domain/Classes` (`SchoolClass`, `Student`), `Domain/Heritages` (`Province`, `Heritage`, `Timeline`, `TimelineEvent`, `Media`,
`HeritageReference`), `Domain/Lessons` (`Lesson`, `LessonHeritage`, `AiGeneration`), `Domain/Questions`, `Domain/Quizzes`
(`Quiz`, `QuizQuestion`, `Attempt`, `AttemptAnswer`), `Domain/Billing` (`Plan`, `Subscription`, `Invoice`, `PaymentProvider`,
`Payment`). Cấu hình EF Core ở `Infrastructure/Persistence/Configurations`, một tệp cho mỗi nhóm bảng.

## 2. Tạo CSDL phát triển

```bash
dotnet tool restore
dotnet user-secrets set "Seed:AdminPassword" "<mật khẩu 8-64 ký tự, có chữ hoa, chữ thường, chữ số>" --project src/DSVHVN.Api

# Cách 1: tạo bảng bằng dotnet-ef rồi nạp dữ liệu khởi tạo
dotnet tool run dotnet-ef database update --project src/DSVHVN.Infrastructure --startup-project src/DSVHVN.Api
ASPNETCORE_ENVIRONMENT=Development dotnet run --project src/DSVHVN.Api --no-launch-profile -- --chi-khoi-tao-csdl

# Cách 2: chạy Api bình thường (Development tự áp migration và nạp dữ liệu khi khởi động)
dotnet run --project src/DSVHVN.Api --launch-profile http
```

`--chi-khoi-tao-csdl`: áp migration, nạp dữ liệu khởi tạo rồi thoát, không mở cổng HTTP. Mọi bước nạp đều chạy lại được
(không nhân đôi, không ghi đè). `dotnet-ef` lấy chuỗi kết nối từ biến môi trường `ConnectionStrings__Default`, không có thì
dùng `sep490_dsvhvn` trên LocalDB.

### Dữ liệu tỉnh/thành và di sản

Khóa cấu hình `Seed:HeritageData:ProvincesFile` và `Seed:HeritageData:HeritagesFile` (đường dẫn tương đối theo thư mục
`src/DSVHVN.Api`). `appsettings.Development.json` trỏ tới `../../seed-data/provinces.json` và `../../seed-data/seed-dot-1.json`
(hai tệp nằm trong repo, thư mục `seed-data/`, bản sao từ dữ liệu của nhóm, đã bỏ phần ghi chú làm việc). Muốn dùng tệp khác thì đặt lại
đường dẫn bằng User Secrets hoặc biến môi trường `Seed__HeritageData__ProvincesFile`; không thấy tệp thì bỏ qua và ghi cảnh báo.

Từ luồng Kho di sản, lần nạp **luôn ghi di sản ở DRAFT** (bỏ qua `status` trong tệp) và quy đổi loại nguồn `GOV_WEBSITE`, `UNESCO` về `WEBSITE`
(`source_type` chỉ nhận `GOV_DOC`, `WEBSITE`, `BOOK`); di sản chỉ lên PUBLISHED qua chức năng xuất bản của quản trị hệ thống
([kho-di-san.md](kho-di-san.md)). Migration `ChuanHoaLoaiNguonThamChieu` (chỉ sửa dữ liệu, không đổi lược đồ) đưa hai loại nguồn cũ về `WEBSITE`
ở database đã nạp từ trước.

- Tỉnh đã có mã thì bỏ qua; di sản đã có slug thì bỏ qua cả di sản (kèm giai đoạn, sự kiện, ảnh, nguồn).
- Dữ liệu không vừa cột (chuỗi quá độ dài, số thập phân không vừa `decimal(p,s)`, giá trị enum lạ, sự kiện thiếu năm) thì
  **không ép**: bỏ qua di sản đó và ghi lý do vào log.
- Trường của tệp không có cột tương ứng được liệt kê trong log và không lưu: `key`, `map_point_note`.

Kết quả nạp ngày 28/09/2026 vào `sep490_dsvhvn_v3_dev`: 34 tỉnh/thành, 20 di sản (PUBLISHED), 37 giai đoạn, 158 sự kiện,
64 ảnh (đều gắn với di sản), 110 nguồn tham chiếu; 0 di sản bị bỏ qua. Kèm 4 vai trò, 4 tài khoản quản trị hệ thống,
gói "Miễn phí" (Development: 365 ngày, 10 giáo viên, 300 lượt AI).

Tìm kiếm không dấu: collation `Vietnamese_CI_AI` bỏ qua dấu thanh ("hoang thanh" tìm ra "Hoàng thành") nhưng coi ă, â, ê, ô,
ơ, ư, đ là chữ riêng ("thang long" không tìm ra "Thăng Long"). Chức năng tìm kiếm di sản cần tự chuẩn hóa chuỗi nếu muốn tìm
được cả trường hợp này.

## 3. Đối chiếu với DBML (phần v3)

Bảng so sánh dưới đây là của thiết kế v3 (27 bảng); phần v4 thêm ở mục 5.

Cách đối chiếu (script của nhóm, ngoài repo): tạo một database tạm từ DBML bằng `dbml2sql` (vá bốn lỗi đã biết: cột enum
`nvarchar(255)` → `nvarchar(20)`, tiền tố `N` cho mô tả, bộ lọc của 4 UNIQUE, `QUOTED_IDENTIFIER`), so cấu trúc với database
do migration tạo (bảng; cột: kiểu, độ dài, NULL, identity, DEFAULT, collation, thứ tự; khóa chính; khóa ngoại và ON DELETE;
CHECK; UNIQUE và bộ lọc; chỉ mục thường; collation), rồi xóa database tạm.

| Chỉ số | Database tạo từ DBML | `sep490_dsvhvn_v3_dev` |
|---|---:|---:|
| Bảng | 27 | 27 |
| Cột | 233 | 233 |
| Khóa ngoại | 40 | 40 |
| CHECK | 19 | 19 |
| UNIQUE có lọc | 4 | 4 |
| UNIQUE thường | 10 | 10 |
| Chỉ mục thường | 0 | 35 |
| Collation | Vietnamese_CI_AI | Vietnamese_CI_AI |

Khác biệt cấu trúc ngoài dự kiến: **0**. Kiểu, độ dài, DEFAULT, biểu thức CHECK, bộ lọc UNIQUE, thứ tự cột, khóa chính đều khớp.

Khác biệt có chủ đích: **0** (so lại ngày 29/09/2026). Trước đó có 29 khác biệt: 28 cột khóa ngoại bắt buộc để ngỏ NULL ở DBML
và `password_reset_tokens.user_id` chỉ ghi Cascade bằng chữ. DBML nay khai báo `not null` cho 28 cột đó và `[delete: cascade]`
cho khóa ngoại này, nên database tạo từ DBML và database do migration tạo khớp nhau về cấu trúc.

**Hai cột thêm ngoài DBML (29/09/2026, luồng Khám phá di sản công khai)**: `heritages.search_name nvarchar(260)` và
`heritages.search_text nvarchar(max)`, cùng NULL được, do migration `ThemCotTimKiemKhongDauChoDiSan` thêm. Lý do: collation
`Vietnamese_CI_AI` chỉ bỏ dấu thanh, còn coi ă, â, ê, ô, ơ, ư, đ là chữ riêng nên "thang long" không tìm ra "Thăng Long". Hai cột
lưu tên (và tên, mô tả ngắn, địa chỉ, nội dung) đã chuẩn hóa thành chữ thường không dấu, do ứng dụng tự tính mỗi khi lưu di sản
và điền cho dữ liệu cũ lúc khởi động; không nhập tay, không trả ra API. Bảng so sánh trên là của thiết kế DBML (233 cột); DBML cần
thêm hai cột này để khớp lại (việc của nhóm cơ sở dữ liệu, không sửa trong repo này). Chi tiết: [kham-pha-di-san.md](kham-pha-di-san.md).

Khác biệt kỹ thuật, không đổi ý nghĩa lược đồ: tên khóa chính, tên CHECK của cột enum và tên UNIQUE (DBML để SQL Server tự
đặt tên, migration đặt `PK_`, `CK_`, `UX_`); 8 UNIQUE một cột khai báo bằng constraint ở DBML, bằng unique index ở migration;
35 chỉ mục thường chỉ có ở migration (34 chỉ mục trên cột khóa ngoại + `IX_audit_logs_created_at`).

## 4. Kiểm thử trên SQL Server

Ngoài bộ test trên SQLite trong bộ nhớ, lớp `SqlServerDatabaseTests` chạy trên **database tạm của LocalDB** (tên
`dsvhvn_tam_a2_…`): Api khởi động áp migration khởi tạo và nạp dữ liệu, test kiểm lược đồ (38 bảng, 354 cột, 60 khóa ngoại,
bốn Cascade, 49 CHECK, 10 UNIQUE có lọc đúng điều kiện, 18 khóa ngoại được NULL, 33 cột enum `nvarchar(20)`, DEFAULT của cột bit và của ngôn ngữ thiết bị,
collation), dữ liệu di sản, luồng web quản trị qua HTTP và các ràng buộc của tài khoản học sinh, bài học, thanh toán; xong thì
xóa database tạm. Máy không có LocalDB thì các test này được bỏ qua (Skip); không có thư mục dữ liệu di sản thì bỏ qua riêng
test nạp di sản.

## 5. Phần CSDL v4 của luồng "Bài học cho lớp theo cấp"

Migration `ThemPhanNoiDungBaiHocTheoCap` (05/10/2026) đưa vào đúng phần của `dsvhvn-v4.dbml` mà luồng cần; các bảng và cột v4 khác (bản dịch,
khách tham quan, quảng cáo, dạng câu hỏi mới...) thuộc các luồng sau và sẽ có migration riêng.

| Thay đổi | Chi tiết |
|---|---|
| Bảng mới `lesson_sections` | Các phần nội dung của bài theo khung của cấp: `id`, `lesson_id` (FK), `section_type` (`STORY`, `IMAGE`, `READING`, `MILESTONE`, `SOURCE_EXCERPT`, `REFLECTION`; `nvarchar(20)` + CHECK), `title`, `body`, `image_url`, `milestone_year`, `event_id` (FK tới `events`, được NULL), `source_citation`, `sort_order`, `created_at`, `updated_at`. Chỉ mục `IX_lesson_sections_lesson_order` (`lesson_id`, `sort_order`). CHECK `CK_lesson_sections_required`: mốc phải có năm, đoạn trích phải có nguồn, hình phải có đường dẫn. Loại phần dùng được theo cấp của lớp kiểm ở tầng code (`LessonFrames`) |
| `ai_generations.lesson_id` | Từ NOT NULL thành được NULL (dịch, tóm tắt di sản không thuộc bài học) |
| `ai_generations.heritage_id` | Cột mới (FK tới `heritages`, được NULL): di sản được dịch hoặc tóm tắt |
| `ai_generations.task_type` | Thêm `HERITAGE_TRANSLATION`, `HERITAGE_SUMMARY` vào CHECK `CK_ai_generations_task_type` (giữ `LESSON_SUMMARY`, `QUIZ_GENERATION`); `AiTaskType` thêm hai giá trị tương ứng |
| CHECK mới `CK_ai_generations_subject` | Mỗi dòng thuộc đúng một bài học (tác vụ `LESSON_SUMMARY`, `QUIZ_GENERATION`) hoặc đúng một di sản (`HERITAGE_TRANSLATION`, `HERITAGE_SUMMARY`). Dòng cũ (đều có bài học) thỏa CHECK mới |
| Không đổi | `lessons` (đã có `class_id`, `access_code` + `UX_lessons_access_code` từ v3), `lesson_heritages`, `quizzes`, `plans`. Cột `lessons.summary` giữ nghĩa "nội dung chính của bài" |

Số liệu sau migration trên SQL Server (kiểm bằng `SqlServerDatabaseTests`): 28 bảng, 248 cột, 43 khóa ngoại (thêm `fk_lesson_sections_lesson_id`,
`fk_lesson_sections_event_id`, `fk_ai_generations_heritage_id`), 22 CHECK (thêm hai của `lesson_sections` và `CK_ai_generations_subject`),
11 khóa ngoại được NULL (thêm `ai_generations.heritage_id`, `ai_generations.lesson_id`, `lesson_sections.event_id`). Chi tiết luồng:
[bai-hoc-theo-cap.md](bai-hoc-theo-cap.md).

## 6. Phần CSDL v4 của luồng "Ngân hàng câu hỏi theo dạng"

Migration `ThemDangCauHoiVaCapPhuHop` (05/10/2026) đưa vào phần của `dsvhvn-v4.dbml` cho 8 dạng câu hỏi và cấp phù hợp; không thêm bảng.

| Thay đổi | Chi tiết |
|---|---|
| `questions` | Thêm `image_url`, `passage`, `passage_source`, `level_min` (NOT NULL, DEFAULT 1), `level_max` (NOT NULL, DEFAULT 3); CHECK `CK_questions_levels`, `CK_questions_passage`; `CK_questions_question_type` nhận đủ 8 dạng |
| `answers` | Thêm `image_url`, `match_content`, `correct_position`, `blank_index`; CHECK `CK_answers_positions` (1..20) |
| Câu cũ | `SINGLE_CHOICE` → cấp 2-3; `TRUE_FALSE` → cấp 2 |
| Chưa làm | `attempt_answers.parts_total`, `parts_correct`, bảng `attempt_answer_parts`: đã làm ở luồng học tập (mục 11) |

Số liệu sau migration: 28 bảng, 257 cột, 43 khóa ngoại, 25 CHECK, 11 khóa ngoại được NULL, DEFAULT thêm hai cột `level_min`, `level_max`. Chi tiết luồng và đường nâng cấp câu cũ:
[ngan-hang-cau-hoi.md](ngan-hang-cau-hoi.md) mục 6.

## 7. Phần CSDL v4 của luồng "Đa ngôn ngữ, AI dịch và tóm tắt di sản"

Migration `ThemBanDichVaTomTatDiSan` (06/10/2026) thêm năm bảng của nhóm Đa ngôn ngữ trong `dsvhvn-v4.dbml`; không sửa bảng cũ. `ai_generations` đã có `heritage_id`, hai loại tác vụ di sản và CHECK `CK_ai_generations_subject`
từ migration của luồng bài học nên không đổi.

| Bảng mới | Cột | Ràng buộc |
|---|---|---|
| `heritage_translations` | `id`, `heritage_id`, `language_code`, `name`, `short_description`, `content`, `address`, `status`, `is_outdated` (DEFAULT 0), `ai_generation_id`, `reviewed_by`, `reviewed_at`, `created_at`, `updated_at` | UNIQUE `UX_heritage_translations_heritage_language`; CHECK `CK_heritage_translations_language_code` (5 mã), `CK_heritage_translations_status` (`en`: `PENDING`, `APPROVED`, `REJECTED`; `ko`, `zh`, `ja`: `MACHINE`; không có `vi`) |
| `timeline_translations` | `id`, `timeline_id`, `language_code`, `name`, `description`, `created_at`, `updated_at` | UNIQUE (`timeline_id`, `language_code`); CHECK `language_code <> 'vi'`; khóa ngoại **Cascade** |
| `event_translations` | như trên, `event_id`, `name`, `description` | như trên, Cascade theo `events` |
| `media_translations` | `id`, `media_id`, `language_code`, `caption`, `created_at`, `updated_at` | UNIQUE (`media_id`, `language_code`); CHECK `language_code <> 'vi'`; Cascade theo `media` |
| `heritage_summaries` | `id`, `heritage_id`, `language_code`, `short_text` (2000), `detailed_text`, `status`, `is_outdated` (DEFAULT 0), `ai_generation_id`, `reviewed_by`, `reviewed_at`, `created_at`, `updated_at` | UNIQUE `UX_heritage_summaries_heritage_language`; CHECK `CK_heritage_summaries_status` (`vi`, `en`: `PENDING`, `APPROVED`, `REJECTED`; `ko`, `zh`, `ja`: `MACHINE`) |

- `language_code` lưu chữ thường (`vi`, `en`, `ko`, `zh`, `ja`; tên thành viên của enum `LanguageCode` cũng viết thường, khác các enum còn lại), `status` lưu `MACHINE`, `PENDING`, `APPROVED`, `REJECTED`; cả hai là `nvarchar(20)`.
  CHECK trạng thái theo ngôn ngữ đã bao luôn danh sách giá trị của enum trạng thái nên không thêm CHECK riêng cho `status`.
- Khóa ngoại tên `fk_{bảng}_{cột}` như DBML; `ai_generation_id`, `reviewed_by` được NULL (bản nhập tay, chưa duyệt, bản dịch máy). Chỉ ba bảng con Cascade; mọi khóa ngoại khác Restrict.
- Nhật ký thao tác thêm hai mã `TRANSLATION_APPROVED`, `TRANSLATION_REJECTED` (cột `audit_logs.action` không có CHECK nên không cần migration) và hai tên đối tượng `heritage_translations`, `heritage_summaries`.

Số liệu sau migration: 33 bảng, 303 cột (thêm 46), 52 khóa ngoại (thêm 9, trong đó 3 Cascade), 35 CHECK (thêm 10), 15 UNIQUE thường (thêm 5), 15 khóa ngoại được NULL (thêm 4), 25 cột enum (thêm 7), hai DEFAULT bit.
Chi tiết luồng: [da-ngon-ngu.md](da-ngon-ngu.md).

## 8. Phần CSDL v4 của luồng "Mô hình 3D di sản"

Migration `ThemMoHinh3DCuaDiSan` (06/10/2026) thêm bảng `heritage_models` của nhóm Đa ngôn ngữ và 3D trong `dsvhvn-v4.dbml`; không sửa bảng cũ.

| Bảng mới | Cột | Ràng buộc |
|---|---|---|
| `heritage_models` | `id`, `heritage_id`, `title` (255), `file_url` (500), `file_format`, `file_size_bytes`, `poster_url` (500), `license_name` (100), `license_url` (500), `author` (255), `source_url` (500), `credit` (500), `status`, `sort_order`, `created_at`, `updated_at`, `deleted_at` | CHECK `CK_heritage_models_file_format` (`GLB`), `CK_heritage_models_status` (`DRAFT`, `PUBLISHED`, `ARCHIVED`), `CK_heritage_models_file_size` (`> 0`); UNIQUE có lọc `UX_heritage_models_visible` (`heritage_id` khi `status = 'PUBLISHED'` và `deleted_at IS NULL`: một mô hình hiển thị mỗi di sản); chỉ mục `IX_heritage_models_heritage_status`; khóa ngoại `fk_heritage_models_heritage_id` **Restrict** |

- `created_at` NOT NULL như các bảng đa ngôn ngữ (ứng dụng luôn điền); `deleted_at` là xóa mềm (gỡ mô hình), bảng thứ chín có `deleted_at`.
- Nhật ký thao tác thêm mã `HERITAGE_MODEL_CHANGED` (không cần migration) và tên đối tượng `heritage_models`.

Số liệu sau migration: 34 bảng, 320 cột (thêm 17), 53 khóa ngoại (thêm 1, Restrict), 38 CHECK (thêm 3), 5 UNIQUE có lọc (thêm 1), 15 UNIQUE thường, 27 cột enum (thêm 2), hai DEFAULT bit.
Chi tiết luồng: [mo-hinh-3d.md](mo-hinh-3d.md).

## 9. Phần CSDL của luồng "Gói và thanh toán VNPay"

Migration `ThemRangBuocGoiVaThanhToan` (06/10/2026) **không thêm bảng và cột** (năm bảng `plans`, `subscriptions`, `invoices`, `payment_providers`, `payments` có từ CSDL v3); chỉ thêm chỉ mục để chính CSDL giữ các quy tắc:

| Chỉ mục | Bảo vệ |
|---|---|
| `UX_plans_name` (duy nhất, lọc `name IS NOT NULL`) | tên gói không trùng, không phân biệt hoa thường và dấu thanh |
| `UX_subscriptions_one_pending` (duy nhất trên `organization_id`, lọc `status = 'PENDING'`) | mỗi trường tối đa một yêu cầu mua chưa thanh toán |
| `UX_payments_one_pending_per_invoice` (duy nhất trên `invoice_id`, lọc `status = 'PENDING'`) | mỗi hóa đơn tối đa một giao dịch chờ |
| `IX_subscriptions_organization_status`, `IX_payments_status_created_at`, `IX_invoices_status_due_at` | tra gói của trường; tác vụ nền tìm giao dịch treo và hóa đơn quá hạn |

Bỏ hai chỉ mục thường `IX_subscriptions_organization_id` và `IX_payments_invoice_id` (chỉ mục mới đã bao trùm cột đầu). Dữ liệu khởi tạo thêm bốn dòng `payment_providers` (chỉ `VNPAY` bật) và, ở môi trường phát triển, hai gói mẫu.
Số liệu sau migration: 34 bảng, 320 cột, 53 khóa ngoại, 38 CHECK, **8 UNIQUE có lọc** (thêm 3), 15 UNIQUE thường. Chi tiết: [goi-thanh-toan.md](goi-thanh-toan.md).

## 10. Luồng "Bài kiểm tra của bài học": không thêm migration

Luồng này dùng `quizzes`, `quiz_questions` của v3 **nguyên trạng**: `dsvhvn-v4.dbml` không đổi hai bảng này (mọi cột và ràng buộc cần cho soạn, phát hành, đóng đã có: `status` DRAFT/PUBLISHED/CLOSED có CHECK, `total_point decimal(6,2)`, `point decimal(5,2)`, khóa chính kép, độ khó, giờ mở, giờ đóng, thời gian làm, hai cờ xáo câu và hiện đáp án). Độ khó của bài học **không lưu**, tính khi truy vấn. Thời gian làm theo cấp, 1-50 câu, điểm bước 0,25 là quy tắc ở tầng code, không có CHECK trong CSDL (đúng ghi chú DBML). `attempts` và `attempt_answers` chỉ được luồng này cập nhật khi đóng bài (tự nộp lượt đang dở); phần v4 của luồng làm bài vẫn chưa thêm. Chi tiết: [bai-kiem-tra.md](bai-kiem-tra.md).

## 11. Luồng "Học tập của học sinh theo cấp": migration `ThemCauTraLoiTungPhan`

Thêm phần v4 của việc làm bài, đúng `dsvhvn-v4.dbml`:

| Thay đổi | Chi tiết |
|---|---|
| `attempt_answers` | Thêm `parts_total smallint NOT NULL DEFAULT 1`, `parts_correct smallint NOT NULL DEFAULT 0`; CHECK `CK_attempt_answers_parts` (`parts_total >= 1 AND parts_correct BETWEEN 0 AND parts_total`) |
| `attempt_answer_parts` (bảng mới, 9 cột) | `id`, `attempt_answer_id`, `answer_id` (NULL), `blank_index tinyint` (NULL), `selected_answer_id` (NULL), `selected_position tinyint` (NULL), `selected_bool bit` (NULL), `response_text nvarchar(255)` (NULL), `is_correct bit NOT NULL DEFAULT 0`; CHECK `CK_attempt_answer_parts_target` (đúng một trong `answer_id`, `blank_index`); UNIQUE có lọc `UX_attempt_answer_parts_answer` (`attempt_answer_id`, `answer_id`) khi `answer_id` không NULL và `UX_attempt_answer_parts_blank` (`attempt_answer_id`, `blank_index`) khi `blank_index` không NULL; 3 khóa ngoại (đều Restrict) |

Dòng cũ của `attempt_answers` (từ luồng đóng bài) lấy giá trị mặc định (1 phần, 0 phần đúng). Phần thêm của migration này: 1 bảng, 11 cột, 3 khóa ngoại (Restrict), 2 CHECK, 2 khóa ngoại được NULL, 2 UNIQUE có lọc, ba DEFAULT
(`is_correct` của bảng mới, `parts_total`, `parts_correct`). Chi tiết: [hoc-tap-theo-cap.md](hoc-tap-theo-cap.md).

## 12. Gộp hai chuỗi nhánh: thứ tự migration và số liệu cuối

Luồng học tập (`ThemCauTraLoiTungPhan`, 06/10/2026 15:05) được làm song song với luồng đa ngôn ngữ, mô hình 3D và gói thanh toán. Các migration không đụng chung bảng nên
được giữ nguyên nội dung; EF Core áp theo thứ tự mã thời gian: `ThemBanDichVaTomTatDiSan` → `ThemCauTraLoiTungPhan` → `ThemMoHinh3DCuaDiSan` → `ThemRangBuocGoiVaThanhToan`.
Database đã có ba migration kia chỉ cần `dotnet ef database update` để áp thêm `ThemCauTraLoiTungPhan`. Ảnh chụp mô hình (`AppDbContextModelSnapshot`) sau khi gộp
khớp model (`dotnet ef migrations has-pending-model-changes` báo không có thay đổi), nên không cần migration đồng bộ.

Số liệu sau khi gộp: **35 bảng, 331 cột, 56 khóa ngoại (4 Cascade), 40 CHECK, 10 UNIQUE có lọc, 15 UNIQUE thường, 17 khóa ngoại được NULL**.
Doanh thu của tổng quan hệ thống đọc thẳng `payments` (SUCCEEDED, `paid_at`) nối `invoices`, `subscriptions`, `plans`; không thêm bảng, cột hay chỉ mục.

## 13. Phần CSDL v4 của luồng "Khách tham quan trên web và app"

Migration `ThemKhachThamQuanVaLichSu` (06/10/2026) thêm hai bảng của nhóm Khách tham quan và quảng cáo trong `dsvhvn-v4.dbml`; không sửa bảng cũ, nên chạy được trên CSDL có dữ liệu. Bảng `ad_unlocks` của
nhóm này thêm ở luồng Quảng cáo Google có thưởng (mục 14).

| Bảng mới | Cột | Ràng buộc |
|---|---|---|
| `guest_devices` | `id`, `device_key` (64), `platform`, `language_code` (DEFAULT `'vi'`), `location_allowed` (bit, DEFAULT 0), `created_at`, `last_seen_at` | UNIQUE thường `UX_guest_devices_device_key`; CHECK `CK_guest_devices_platform` (`ANDROID`, `IOS`, `WEB`), `CK_guest_devices_language_code` (`vi`, `en`, `ko`, `zh`, `ja`) |
| `guest_activities` | `id`, `guest_device_id`, `activity_type`, `heritage_id` (được NULL), `search_query` (255), `language_code`, `created_at` | CHECK `CK_guest_activities_activity_type` (`SEARCH`, `VIEW`, `READ_SUMMARY`, `LISTEN`, `VIEW_3D`), `CK_guest_activities_language_code`, `CK_guest_activities_target` (tìm kiếm cần từ khóa, loại khác cần di sản); chỉ mục `IX_guest_activities_device_time` (`guest_device_id`, `created_at`); khóa ngoại `fk_guest_activities_guest_device_id`, `fk_guest_activities_heritage_id` **Restrict** |

- Không có `deleted_at`: lịch sử của khách **xóa hẳn** (khách xóa, tác vụ nền xóa lượt quá 90 ngày, mỗi thiết bị giữ tối đa 500 lượt gần nhất).
- Hai bảng không có cột vị trí, địa chỉ IP hay thông tin cá nhân. Mã thiết bị không ghép với `users`; không có khóa ngoại nào tới `users`.
- Không ghi nhật ký thao tác cho hoạt động của khách (đã có lịch sử khách).

Số liệu sau migration: 37 bảng, 345 cột (thêm 14), 58 khóa ngoại (thêm 2, Restrict), 45 CHECK (thêm 5), 10 UNIQUE có lọc, 16 UNIQUE thường (thêm 1), 31 cột enum (thêm 4), hai DEFAULT mới (`language_code`, `location_allowed`).
Chi tiết luồng: [khach-tham-quan.md](khach-tham-quan.md).

## 14. Phần CSDL v4 của luồng "Quảng cáo Google có thưởng"

Migration `ThemLuotMoKhoaQuangCao` (06/10/2026) thêm bảng `ad_unlocks` của nhóm Khách tham quan và quảng cáo trong `dsvhvn-v4.dbml`; không sửa bảng cũ, nên chạy được trên CSDL có dữ liệu.

| Bảng mới | Cột | Ràng buộc |
|---|---|---|
| `ad_unlocks` | `id`, `guest_device_id`, `heritage_id`, `platform` (`ANDROID`, `IOS`, `WEB`), `ad_network` (`ADMOB`, `AD_MANAGER`), `transaction_id` (255), `ad_unit_id` (100, được NULL), `unlocked_at`, `expires_at` | UNIQUE thường `UX_ad_unlocks_network_transaction` (`ad_network`, `transaction_id`); CHECK `CK_ad_unlocks_platform`, `CK_ad_unlocks_ad_network`, `CK_ad_unlocks_network_platform` (AdMob chỉ Android hoặc iOS, Ad Manager chỉ web), `CK_ad_unlocks_expiry` (`expires_at` > `unlocked_at`); chỉ mục `IX_ad_unlocks_device_heritage` (`guest_device_id`, `heritage_id`, `expires_at`); khóa ngoại `fk_ad_unlocks_guest_device_id`, `fk_ad_unlocks_heritage_id` **Restrict** |

- Không có `deleted_at`: lượt mở khóa **xóa hẳn** khi cũ hơn 12 tháng (tác vụ nền). Không có bảng chiến dịch quảng cáo, không lưu doanh thu, địa chỉ IP, mã quảng cáo của người xem hay nội dung quảng cáo.
- Nguồn báo không có cột riêng: suy từ `ad_network` (AdMob do máy chủ xác minh với Google, Ad Manager do trình duyệt báo).
- Mã thao tác mới `AD_REWARD_REJECTED` của `audit_logs.action` (cột không có CHECK): phần thưởng bị từ chối, `target_type` = `ad_unlocks`, `new_value` ghi lý do, mạng quảng cáo, nền tảng; lượt hợp lệ và lần gọi lại trùng mã giao dịch không ghi.

Số liệu sau migration: 38 bảng, 354 cột (thêm 9), 60 khóa ngoại (thêm 2, Restrict), 49 CHECK (thêm 4), 10 UNIQUE có lọc, 17 UNIQUE thường (thêm 1), 33 cột enum (thêm 2), không thêm DEFAULT.
Chi tiết luồng: [quang-cao-google.md](quang-cao-google.md).

## 15. Phần CSDL của luồng "Cấp 1 dạng luyện tập, album di sản"

Migration `ThemKiemTungCauVaBaiHocDaXong` (25/10/2026), không sửa bảng cũ ngoài một cột có giá trị mặc định, nên chạy được trên CSDL có dữ liệu.

| Thay đổi | Cột | Ràng buộc |
|---|---|---|
| Cột mới `attempt_answers.try_count` | `tinyint NOT NULL DEFAULT 0`: số lần em đã kiểm câu (cấp 1); từ 1 trở lên thì câu trả lời đã lưu là lần đầu, đã chốt để chấm | DEFAULT `(CONVERT([tinyint],(0)))` |
| Bảng mới `lesson_completions` | `id` (bigint, identity), `student_id`, `lesson_id`, `completed_at` (`datetime2(3)` NOT NULL) | UNIQUE thường `UX_lesson_completions_student_lesson` (`student_id`, `lesson_id`); chỉ mục `IX_lesson_completions_lesson_id`; khóa ngoại `fk_lesson_completions_student_id`, `fk_lesson_completions_lesson_id` **Restrict** |

Số liệu sau migration: 40 bảng, 369 cột trong database, 63 khóa ngoại (thêm 2), 51 CHECK, 10 UNIQUE có lọc, 19 UNIQUE thường (thêm 1). Chi tiết luồng: [hoc-tap-theo-cap.md](hoc-tap-theo-cap.md) mục 9.

## 16. Phần CSDL của luồng "Giọng đọc tự host"

Migration `ThemBoNhoDemGiongDoc` (25/10/2026), chỉ thêm bảng, nên chạy được trên CSDL có dữ liệu.

| Bảng mới | Cột | Ràng buộc |
|---|---|---|
| `speech_clips` | `id` (bigint, identity), `text_hash` (char(64), không Unicode: SHA-256 hex thường của giọng và chữ đã gộp khoảng trắng), `voice` (varchar(100)), `storage_key` (varchar(500): khóa tệp trong kho, dạng `giong-doc/{giọng}/{băm}.mp3`), `duration_ms` (int), `byte_size` (int), `created_at` (`datetime2(3)` NOT NULL) | UNIQUE thường `UX_speech_clips_hash_voice` (`text_hash`, `voice`); CHECK `CK_speech_clips_duration`, `CK_speech_clips_byte_size` (cả hai > 0); không khóa ngoại |

- Bảng chỉ giữ băm, không giữ chữ gốc (chữ có thể là nội dung bài học của giáo viên). Hai lần sinh cùng một băm chạm nhau ở UNIQUE thì lần thua dùng lại dòng của lần thắng.
- Không có `deleted_at` hay `updated_at`: một dòng là một tệp MP3 không đổi; muốn tạo lại thì xóa dòng (và tệp nếu muốn).

Số liệu sau migration: 41 bảng, 376 cột trong database (thêm 7), 63 khóa ngoại, 53 CHECK (thêm 2), 10 UNIQUE có lọc, 20 UNIQUE thường (thêm 1). Chi tiết luồng: [giong-doc.md](giong-doc.md).

## 17. Phần CSDL của luồng "Thư viện bài mẫu và viết lại một phần bằng AI"

Migration `ThemThuVienBaiMauVaVietLaiMotPhan` (10/11/2026), chỉ thêm cột và ràng buộc (và nới một cột), nên chạy được trên CSDL có dữ liệu. Không có câu SQL nào dùng cột mới trong cùng migration nên không cần bọc `EXEC`.
Script idempotent chạy thử từ migration ngay trước, như CI.

| Bảng | Thay đổi |
|---|---|
| `lessons` | Thêm `sample_status` (nvarchar(20) NULL, CHECK `CK_lessons_sample_status` IN `PENDING`, `APPROVED`, `REJECTED`; NULL là không ở thư viện), `sample_requested_at` (`datetime2(3)` NULL), `sample_reviewed_at` (`datetime2(3)` NULL), `sample_reviewed_by` (bigint NULL, khóa ngoại `fk_lessons_sample_reviewed_by` tới `users`, NO ACTION), `sample_note` (nvarchar(500) NULL), `source_lesson_id` (bigint NULL, khóa ngoại `fk_lessons_source_lesson_id` tới chính `lessons`, NO ACTION) |
| `lessons` (chỉ mục) | `IX_lessons_sample_status` lọc `[sample_status] IS NOT NULL`; `IX_lessons_source_lesson_id` lọc `[source_lesson_id] IS NOT NULL`; `IX_lessons_sample_reviewed_by` (chỉ mục khóa ngoại thường) |
| `ai_generations` | `task_type` nhận thêm `LESSON_SECTION_REWRITE`: **cột nới từ nvarchar(20) lên nvarchar(30)** vì giá trị mới dài 22 ký tự; hai CHECK `CK_ai_generations_task_type` và `CK_ai_generations_subject` được dựng lại (loại mới thuộc nhánh "gắn bài học" của `CK_ai_generations_subject`) |

- Trạng thái thư viện về NULL (xóa cả `sample_requested_at`, `sample_reviewed_at`, `sample_reviewed_by`, `sample_note`) khi giáo viên rút bài, lưu trữ hoặc xóa bài. Sửa nội dung bài đang `APPROVED` thì về `PENDING` và `sample_requested_at` = lúc lưu.
- `source_lesson_id` chỉ ghi khi dùng bài mẫu từ thư viện (nhân bản thường không ghi). Số "lượt dùng" của bài mẫu là số bài có `source_lesson_id` trỏ tới nó, kể cả bài đã bị xóa mềm (lượt dùng đã xảy ra).
- Mã thao tác mới của `audit_logs.action` (cột không có CHECK nên không đụng CSDL): `LESSON_SAMPLE_REQUESTED`, `LESSON_SAMPLE_WITHDRAWN`, `LESSON_SAMPLE_APPROVED`, `LESSON_SAMPLE_REJECTED`, `LESSON_SAMPLE_USED`, đối tượng `target_type` = `lessons`.

Số liệu sau migration: 43 bảng, 398 cột trong database (thêm 6), 71 khóa ngoại (thêm 2), 55 CHECK (thêm 1), 10 UNIQUE có lọc, 21 UNIQUE thường. Chi tiết luồng: [bai-hoc-theo-cap.md](bai-hoc-theo-cap.md) mục 10 và 11.

## 18. Phần CSDL của luồng "Chủ đề chương trình"

Migration `ThemChuDeChuongTrinh` (10/11/2026): thêm hai bảng và **nạp sẵn dữ liệu**. Hai bảng vừa tạo trong cùng migration nên mỗi câu lệnh dữ liệu bọc `EXEC(N'...')` (chạy ở lô riêng; script idempotent chạy thử từ migration ngay trước, như CI).

| Bảng mới | Cột | Ràng buộc |
|---|---|---|
| `curriculum_topics` | `id` (int, identity), `subject` (nvarchar(100) NOT NULL: tên môn đúng văn bản), `grade` (tinyint NOT NULL), `group_title` (nvarchar(255) NOT NULL: chủ đề lớn), `title` (nvarchar(255) NOT NULL: nội dung), `description` (nvarchar(1000) NULL), `local_province` (bit NOT NULL, mặc định 0), `sort_order` (int NOT NULL), `source_url` (nvarchar(500) NULL), `is_active` (bit NOT NULL, mặc định 1), `created_at`, `updated_at` (`datetime2(3)` NULL) | CHECK `CK_curriculum_topics_grade` (1-12, từ migration `BoChuDeChuongTrinhTieuHoc` là 6-12); UNIQUE thường `UX_curriculum_topics_grade_subject_group_title` (`grade`, `subject`, `group_title`, `title`) |
| `heritage_curriculum_topics` | `heritage_id` (bigint NOT NULL), `topic_id` (int NOT NULL) | khóa chính (`heritage_id`, `topic_id`); `fk_heritage_curriculum_topics_heritage_id` tới `heritages` (NO ACTION), `fk_heritage_curriculum_topics_topic_id` tới `curriculum_topics` (CASCADE); chỉ mục `IX_heritage_curriculum_topics_topic_id` |

- **Dữ liệu nạp sẵn:** 40 chủ đề từ `seed-data/chu-de-chuong-trinh.json` (khối 4, 5: Lịch sử và Địa lí; khối 10: Lịch sử), mỗi chủ đề một câu `EXEC` chèn chủ đề rồi chèn liên kết bằng `INSERT ... SELECT` từ `heritages` theo `h.slug IN (...)` (slug chưa có thì bỏ qua, nên CSDL trống của CI chỉ có chủ đề, không có liên kết).
  Khối câu lệnh do `scripts/chu-de-chuong-trinh/sinh_sql_chu_de.py` sinh từ tệp JSON (`--chen-vao` thay phần giữa hai dòng đánh dấu của migration; `--sql` in SQL thuần để chạy thử bằng sqlcmd). Hai chủ đề "Địa phương em" có `local_province` = 1 và không có liên kết.
- Down xóa hai bảng (kèm dữ liệu). Không xóa cứng chủ đề trong ứng dụng: ngừng dùng bằng `is_active` = 0, liên kết giữ nguyên.
- Mã thao tác mới của `audit_logs.action` (không có CHECK nên không đụng CSDL): `CURRICULUM_TOPIC_CREATED`, `CURRICULUM_TOPIC_UPDATED`, `CURRICULUM_TOPIC_DEACTIVATED`, `CURRICULUM_TOPIC_ACTIVATED`, `CURRICULUM_TOPIC_HERITAGES_CHANGED`, đối tượng `target_type` = `curriculum_topics`.

Số liệu sau migration: 45 bảng, 412 cột trong database (thêm 14), 73 khóa ngoại (thêm 2), 56 CHECK (thêm 1), 11 UNIQUE có lọc, 22 UNIQUE thường (thêm 1). Chi tiết luồng: [bai-hoc-theo-cap.md](bai-hoc-theo-cap.md) mục 12.

Migration `BoChuDeChuongTrinhTieuHoc` (08/12/2026): hệ thống chỉ phục vụ cấp 2 và cấp 3, nên xóa các chủ đề có `grade` < 6 (30 chủ đề Lịch sử và Địa lí lớp 4, lớp 5; liên kết với di sản xóa theo khóa ngoại CASCADE)
và đổi `CK_curriculum_topics_grade` thành 6-12. Không bảng, cột, khóa ngoại nào đổi. Down trả ràng buộc về 1-12 và nạp lại đúng 30 chủ đề cũ bằng cùng câu lệnh của migration tạo bảng. `seed-data/chu-de-chuong-trinh.json` chỉ còn 10 chủ đề lớp 10.

## 19. Phần CSDL của luồng "Khối, môn học và năm học"

Migration `ThemKhoiMonHocVaNamHoc` (16/12/2026), làm theo góp ý của hội đồng (thiết kế dữ liệu quá mỏng): khối, môn học và năm học thành bảng riêng thay cho cột chữ.
Câu lệnh chuyển dữ liệu bọc `EXEC(N'...')` để chạy được trong script idempotent; chạy thử trên bản sao CSDL có dữ liệu thật rồi xóa bản sao.

| Bảng mới | Cột | Ràng buộc |
|---|---|---|
| `grades` | `id` (tinyint, là số khối 1-12, không identity), `name` (nvarchar(20) NOT NULL, "Khối 1"…), `school_level` (tinyint NOT NULL, 1-3) | CHECK `CK_grades_id` (1-12), `CK_grades_school_level` (1-3); nạp sẵn 12 dòng |
| `subjects` | `id` (int, identity), `name` (nvarchar(100) NOT NULL), `is_active` (bit, mặc định 1), `sort_order` (int NOT NULL), `created_at`, `updated_at` | UNIQUE thường `UX_subjects_name` (collation Vietnamese_CI_AI nên không phân biệt hoa thường và dấu); nạp sẵn 3 môn: Tự nhiên và Xã hội (1), Lịch sử và Địa lí (2), Lịch sử (3) |
| `grade_subjects` | `id` (int, identity), `grade_id` (tinyint NOT NULL), `subject_id` (int NOT NULL), `is_active` (bit, mặc định 1) | UNIQUE thường `UX_grade_subjects_grade_subject` (`grade_id`, `subject_id`); khóa ngoại tới `grades`, `subjects` (NO ACTION); nạp sẵn 12 dòng, mã = số khối (khối 1-3 môn 1, 4-9 môn 2, 10-12 môn 3) |
| `school_years` | `id` (bigint, identity), `organization_id` (bigint NOT NULL), `name` (nvarchar(20) NOT NULL, dạng `YYYY-YYYY` hai năm liên tiếp), `start_date`, `end_date` (date NOT NULL), `status` (nvarchar(20) NOT NULL: `ACTIVE`, `CLOSED`), `created_at`, `updated_at` | UNIQUE thường `UX_school_years_organization_name`; CHECK `CK_school_years_name`, `CK_school_years_dates` (bắt đầu trước kết thúc), `CK_school_years_status`; `fk_school_years_organization_id` (NO ACTION) |

- `classes`: thêm `school_year_id` (bigint NOT NULL, `fk_classes_school_year_id`), **bỏ** `school_year`; `grade` thành khóa ngoại `fk_classes_grade` tới `grades`.
  Chuyển dữ liệu: cắt khoảng trắng; giá trị trống hoặc sai dạng lấy năm học chứa `created_at` (từ tháng 8 tính là năm học mới); mỗi cặp (trường, năm học) thành một dòng `school_years` đang mở, ngày mặc định 05/09 - 31/05.
- `curriculum_topics`: thêm `grade_subject_id` (int NOT NULL, `fk_curriculum_topics_grade_subject_id`), **bỏ** `subject`, `grade` và `CK_curriculum_topics_grade`;
  `UX_curriculum_topics_grade_subject_group_title` giữ tên, đổi thành (`grade_subject_id`, `group_title`, `title`). Môn trống lấy môn mặc định của khối; môn chưa có thì thêm vào `subjects` (thứ tự từ 110), cặp khối - môn chưa có thì thêm vào `grade_subjects`.
- Down thêm lại `classes.school_year`, `curriculum_topics.subject`, `grade` (đổ dữ liệu từ bảng mới), dựng lại UNIQUE và CHECK cũ (6-12) rồi xóa bốn bảng.
- Mã thao tác mới của `audit_logs.action`: `SUBJECT_CREATED`, `SUBJECT_UPDATED`, `SUBJECT_DEACTIVATED`, `SUBJECT_ACTIVATED`, `GRADE_SUBJECT_ADDED`, `GRADE_SUBJECT_DEACTIVATED`, `GRADE_SUBJECT_ACTIVATED`,
  `SCHOOL_YEAR_CREATED`, `SCHOOL_YEAR_UPDATED`, `SCHOOL_YEAR_CLOSED`, `SCHOOL_YEAR_REOPENED`; đối tượng `subjects`, `grade_subjects`, `school_years`.

Số liệu sau migration: 49 bảng, 433 cột, 79 khóa ngoại (thêm 6), 61 CHECK (thêm 5, bớt 1), 11 UNIQUE có lọc, 25 UNIQUE thường (thêm 3). Sơ đồ trong `docs/so-do` chưa vẽ lại.

## 20. Phần CSDL của luồng "Giao bài học cho nhiều lớp theo kế hoạch dạy học"

Migration `GiaoBaiHocChoNhieuLopTheoKeHoach` (16/12/2026), tiếp góp ý của hội đồng: bài học viết một lần cho **một môn của một khối** rồi giao cho nhiều lớp,
nằm trong **kế hoạch dạy học** có thứ tự của từng năm học; mã bài học thuộc từng lần giao cho lớp. Câu lệnh chuyển dữ liệu bọc `EXEC(N'...')`.

| Bảng mới | Cột | Ràng buộc |
|---|---|---|
| `teaching_plans` | `id` (bigint, identity), `school_year_id` (bigint NOT NULL), `grade_subject_id` (int NOT NULL), `created_by` (bigint NOT NULL), `created_at`, `updated_at` | UNIQUE thường `UX_teaching_plans_school_year_grade_subject`; khóa ngoại tới `school_years`, `grade_subjects`, `users` (NO ACTION) |
| `planned_lessons` | `id` (bigint, identity), `teaching_plan_id` (bigint NOT NULL), `lesson_id` (bigint NOT NULL), `sort_order` (int NOT NULL), `requires_previous` (bit, mặc định 0) | UNIQUE thường `UX_planned_lessons_plan_lesson` (`teaching_plan_id`, `lesson_id`); chỉ mục `IX_planned_lessons_plan_order`; khóa ngoại tới `teaching_plans`, `lessons` (NO ACTION) |
| `assigned_lessons` | `id` (bigint, identity), `planned_lesson_id` (bigint NOT NULL), `class_id` (bigint NOT NULL), `access_code` (nvarchar(10) NULL), `open_at`, `due_at` (`datetime2(3)` NULL), `assigned_by` (bigint NOT NULL), `assigned_at` (`datetime2(3)` NOT NULL), `notified_at` (`datetime2(3)` NULL) | UNIQUE thường `UX_assigned_lessons_planned_lesson_class`; UNIQUE có lọc `UX_assigned_lessons_access_code` WHERE `access_code IS NOT NULL` (không lọc xóa mềm: mã không cấp lại); CHECK `CK_assigned_lessons_due_after_open`; khóa ngoại tới `planned_lessons`, `classes`, `users` (NO ACTION) |

- `lessons`: **bỏ** `class_id`, `access_code` (cùng `UX_lessons_access_code`, `IX_lessons_class_id`, `fk_lessons_class_id`); thêm `organization_id` (bigint NOT NULL), `grade_subject_id` (int NOT NULL),
  `curriculum_topic_id` (int NULL), khóa ngoại `fk_lessons_organization_id`, `fk_lessons_grade_subject_id`, `fk_lessons_curriculum_topic_id` (NO ACTION).
- `student_notifications`: thêm `assigned_lesson_id` (bigint NULL, `fk_student_notifications_assigned_lesson_id`, NO ACTION).
- Chuyển dữ liệu: trường của bài là trường của lớp cũ, môn của khối là môn nạp sẵn của khối của lớp (mã bằng số khối); mỗi cặp (năm học của lớp, môn của khối) một kế hoạch
  (người tạo là giáo viên của bài tạo sớm nhất); bài vào kế hoạch theo thứ tự tạo, `requires_previous` = 0; mỗi bài (kể cả đã xóa mềm) được giao cho lớp cũ **giữ nguyên mã cũ**
  (bài nháp mã để trống, xuất bản sẽ sinh mã); `notified_at` là lần gửi thông báo bài học gần nhất; thông báo cũ trỏ tới lần giao cho lớp của em nhận. Trạng thái thư viện bài mẫu không đổi.
- Down thêm lại `lessons.class_id`, `access_code` lấy từ lần giao sớm nhất của bài (các lần giao khác mất); bài chưa giao lớp nào lấy một lớp của trường, ưu tiên đúng khối; rồi xóa ba bảng mới.
- Kiểm thử migration trên SQL Server: `Integration/TeachingPlanMigrationTests` (dữ liệu cũ đi lên, đi xuống, áp lại). Đã chạy thử trên bản sao của CSDL demo (6 bài, 3 lớp):
  lên thì 3 kế hoạch, mỗi bài giao cho lớp cũ giữ nguyên mã; xuống thì lớp và mã của bài trở lại như cũ.

Số liệu sau migration: 52 bảng, 455 cột, 90 khóa ngoại (thêm 12, bớt 1), 62 CHECK, 11 UNIQUE có lọc, 28 UNIQUE thường. Sơ đồ trong `docs/so-do` chưa vẽ lại.

## 21. Phần CSDL của luồng "Ghi danh, phân công giảng dạy và đợt kiểm tra theo lớp"

Migration `GhiDanhPhanCongVaDotKiemTra` (16/12/2026), tiếp góp ý của hội đồng: học sinh thuộc lớp qua **ghi danh** (giữ lịch sử khi chuyển lớp, lên lớp),
lớp có **giáo viên dạy từng môn** bên cạnh giáo viên chủ nhiệm, và mỗi bài kiểm tra có **một đợt cho mỗi lớp được giao bài** với giờ mở, giờ đóng, mã riêng.
Câu lệnh chuyển dữ liệu bọc `EXEC(N'...')`.

| Bảng mới | Cột | Ràng buộc |
|---|---|---|
| `enrollments` | `id` (bigint, identity), `student_id`, `class_id` (bigint NOT NULL), `status` (nvarchar(20) NOT NULL: `ACTIVE`, `TRANSFERRED`, `COMPLETED`), `enrolled_at` (`datetime2(3)` NOT NULL), `left_at` (`datetime2(3)` NULL) | UNIQUE thường `UX_enrollments_student_class`; UNIQUE có lọc `UX_enrollments_student_active` WHERE `status = 'ACTIVE'` (mỗi em tối đa một lớp hiện tại); chỉ mục `IX_enrollments_class_status`; CHECK `CK_enrollments_status`, `CK_enrollments_left_after_enrolled`; khóa ngoại tới `students`, `classes` (NO ACTION) |
| `teaching_assignments` | `id` (bigint, identity), `teacher_id` (bigint NOT NULL), `class_id` (bigint NOT NULL), `grade_subject_id` (int NOT NULL), `assigned_at` (`datetime2(3)` NOT NULL) | UNIQUE thường `UX_teaching_assignments_class_grade_subject` (mỗi môn của lớp một giáo viên); chỉ mục `IX_teaching_assignments_teacher_id`; khóa ngoại tới `users`, `classes`, `grade_subjects` (NO ACTION) |
| `quiz_sessions` | `id` (bigint, identity), `quiz_id`, `assigned_lesson_id` (bigint NOT NULL), `open_at`, `close_at` (`datetime2(3)` NULL), `access_code` (nvarchar(10) NULL), `status` (nvarchar(20) NOT NULL: `ACTIVE`, `CLOSED`), `created_at` (`datetime2(3)` NOT NULL) | UNIQUE thường `UX_quiz_sessions_quiz_assigned_lesson`; UNIQUE có lọc `UX_quiz_sessions_access_code` WHERE `access_code IS NOT NULL`; chỉ mục `IX_quiz_sessions_assigned_lesson_id`; CHECK `CK_quiz_sessions_status`, `CK_quiz_sessions_close_after_open`; khóa ngoại tới `quizzes`, `assigned_lessons` (NO ACTION) |

- `students`: **bỏ** `class_id` (cùng `IX_students_class_id`, `fk_students_class_id`); thêm `organization_id` (bigint NOT NULL, `IX_students_organization_id`, `fk_students_organization_id`).
- `quizzes`: **bỏ** `open_at`, `close_at`, `access_code` (cùng `UX_quizzes_access_code`): giờ và mã nằm ở đợt kiểm tra của từng lớp.
- `attempts`: thêm `quiz_session_id` (bigint NOT NULL, `fk_attempts_quiz_session_id`); `UX_attempts_quiz_student` đổi thành chỉ mục thường `IX_attempts_quiz_student`
  và UNIQUE mới `UX_attempts_quiz_session_student` (mỗi em một lượt trong đợt của lớp; em chuyển lớp làm được bài ở đợt của lớp mới).
- Chuyển dữ liệu: trường của học sinh là trường của lớp cũ; mỗi em một ghi danh `ACTIVE` vào lớp cũ (ngày ghi danh là ngày tạo tài khoản); mỗi lớp một phân công cho giáo viên
  chủ nhiệm dạy môn nạp sẵn của khối (mã bằng số khối); mỗi bài kiểm tra một đợt cho mỗi lần giao bài học của nó, chép giờ mở, giờ đóng của bài, `CLOSED` nếu bài đã đóng;
  mã bài kiểm tra cũ thuộc đợt của lần giao sớm nhất (các đợt khác chưa có mã, giáo viên phát hành lại hoặc hệ thống sinh khi cần); lượt làm bài gắn vào đợt của lớp hiện tại của em,
  không có thì vào đợt sớm nhất. Còn lượt nào chưa gắn được đợt thì migration dừng lại báo lỗi.
- Down thêm lại `students.class_id` (lớp đang học, không có thì lớp ghi danh gần nhất, không có nữa thì một lớp của trường), `quizzes.open_at`, `close_at`, `access_code`
  lấy từ đợt sớm nhất; xóa các lượt làm bài thừa của cùng em trong cùng bài (giữ lượt có mã nhỏ nhất, xóa cả câu trả lời của lượt bị xóa) để dựng lại `UX_attempts_quiz_student`; rồi xóa ba bảng mới.
- Kiểm thử migration trên SQL Server: `Integration/EnrollmentMigrationTests` (dữ liệu cũ đi lên, chuyển lớp rồi đi xuống, áp lại).

Số liệu sau migration: 55 bảng, 472 cột, 98 khóa ngoại, 66 CHECK, 11 UNIQUE có lọc, 31 UNIQUE thường. Sơ đồ trong `docs/so-do` chưa vẽ lại.

## 22. Phần CSDL của luồng "Học liệu cho câu hỏi và phần bài học"

Migration `ThemHocLieuChoCauHoiVaPhanBaiHoc` (16/12/2026), theo góp ý của hội đồng: câu hỏi và phần bài học mang được **ảnh, âm thanh, video, mô hình 3D**.
Không chuyển dữ liệu: `questions.image_url`, `answers.image_url`, `lesson_sections.image_url` giữ nguyên cách dùng cũ. Down xóa ba bảng (tệp đã tải lên vẫn nằm trong kho).

| Bảng mới | Cột | Ràng buộc |
|---|---|---|
| `learning_resources` | `id` (bigint, identity), `organization_id` (bigint NULL: NULL là học liệu chung), `resource_type` (nvarchar(20) NOT NULL: `IMAGE`, `AUDIO`, `VIDEO`, `MODEL_3D`), `media_id`, `heritage_model_id` (bigint NULL), `file_url` (nvarchar(500) NULL), `title` (nvarchar(255) NOT NULL), `alt_text`, `credit` (nvarchar(500) NULL), `start_second`, `end_second` (int NULL), `camera_orbit` (nvarchar(64) NULL), `created_by` (bigint NOT NULL), `created_at` (`datetime2(3)` NOT NULL), `updated_at`, `deleted_at` (`datetime2(3)` NULL) | CHECK `CK_learning_resources_resource_type`; `CK_learning_resources_one_source` (đúng một trong `media_id`, `heritage_model_id`, `file_url`); `CK_learning_resources_model_source` (`MODEL_3D` khi và chỉ khi có `heritage_model_id`); `CK_learning_resources_alt_text` (ảnh, mô hình 3D phải có `alt_text`); `CK_learning_resources_clip` (đoạn phát chỉ ở âm thanh, video; giây ≥ 0, kết thúc > 0, bắt đầu < kết thúc); `CK_learning_resources_camera_orbit` (chỉ ở mô hình 3D); chỉ mục `IX_learning_resources_organization` (`organization_id`, `deleted_at`), `IX_learning_resources_media_id`, `IX_learning_resources_heritage_model_id`, `IX_learning_resources_created_by`; khóa ngoại tới `organizations`, `media`, `heritage_models`, `users` (NO ACTION) |
| `question_resources` | `question_id`, `resource_id` (bigint NOT NULL, khóa chính ghép), `sort_order` (int NOT NULL) | CHECK `CK_question_resources_sort_order` (1-3) + UNIQUE thường `UX_question_resources_question_sort_order` ⇒ tối đa 3 học liệu một câu; chỉ mục `IX_question_resources_resource_id`; khóa ngoại tới `questions`, `learning_resources` (NO ACTION) |
| `lesson_section_resources` | `section_id`, `resource_id` (bigint NOT NULL, khóa chính ghép), `sort_order` (int NOT NULL) | CHECK `CK_lesson_section_resources_sort_order` (1-3) + UNIQUE thường `UX_lesson_section_resources_section_sort_order`; chỉ mục `IX_lesson_section_resources_resource_id`; khóa ngoại tới `lesson_sections` (**CASCADE**: phần bài học dựng lại mỗi lần lưu) và `learning_resources` (NO ACTION) |

- Quy tắc nằm ở dịch vụ (khác bảng nên không CHECK được): loại của dòng `media` phải khớp loại học liệu; mô hình 3D phải đang xuất bản (`PUBLISHED`, chưa gỡ, di sản đang xuất bản)
  khi tạo và khi gắn; học liệu lấy từ di sản gắn vào câu thì phải thuộc di sản của câu, gắn vào phần bài học thì thuộc một di sản của bài; chỉ gắn học liệu của trường mình hoặc học liệu chung.
- Gỡ một dòng `media` khỏi thư viện (xóa ảnh, xóa sự kiện, xóa giai đoạn): học liệu lấy từ dòng đó chuyển sang giữ `file_url` = đường dẫn và `credit` = ghi công của ảnh, nên vẫn hiện.
- Kiểm thử migration trên SQL Server: `Integration/LearningResourceMigrationTests` (ràng buộc, hoàn tác, áp lại).

Số liệu sau migration: 58 bảng, 494 cột, 106 khóa ngoại, 74 CHECK, 11 UNIQUE có lọc, 33 UNIQUE thường, 23 migration. Sơ đồ trong `docs/so-do` chưa vẽ lại.

## 23. Phần CSDL của luồng "Thẩm định sự kiện và hồ sơ dựng mô hình 3D"

Migration `ThamDinhSuKienVaHoSoDung3D` (17/12/2026), theo góp ý của hội đồng: sự kiện của dòng thời gian được người thẩm định xác nhận trước khi dùng, và việc dựng 3D
đi theo một hồ sơ truy được nguồn. Không chuyển dữ liệu. Down xóa sáu bảng và cột `heritage_models.reconstruction_id`.

| Bảng mới | Cột | Ràng buộc |
|---|---|---|
| `event_verifications` | `id`, `event_id`, `reviewer_name` (nvarchar(255) NOT NULL: chuyên gia, quản trị hệ thống ghi hộ), `recorded_by` (bigint NOT NULL), `result` (nvarchar(20) NOT NULL: `CONFIRMED`, `REJECTED`, `NEEDS_MORE_SOURCES`), `note` (nvarchar(2000) NULL), `verified_at`, `created_at` (NOT NULL) | CHECK `CK_event_verifications_result`; chỉ mục `IX_event_verifications_event_verified_at`; khóa ngoại tới `events` (**CASCADE**: xóa sự kiện xóa lịch sử thẩm định), `users` (NO ACTION) |
| `event_verification_references` | `verification_id`, `reference_id` (khóa chính ghép) | khóa ngoại tới `event_verifications`, `heritage_references` (cả hai **CASCADE**: xóa nguồn chỉ gỡ dòng nối) |
| `reconstructions` | `id`, `heritage_id`, `title`, `target_period` (nvarchar(255) NOT NULL), `method` (`FROM_PHOTOS`, `FROM_DRAWINGS`, `FROM_TEMPLATE`), `status` (`COLLECTING`, `MODELING`, `REVIEWING`, `PUBLISHED`, `CANCELLED`), `heritage_model_id` (NULL), `template_key` (nvarchar(50) NULL), `template_params` (nvarchar(max) NULL, đối tượng JSON), `note`, `status_note` (nvarchar(2000) NULL), `created_by`, `created_at`, `updated_at`, `published_at`, `deleted_at` | CHECK cách dựng, trạng thái; `CK_reconstructions_template` (khuôn mẫu chỉ ở `FROM_TEMPLATE`); `CK_reconstructions_published_at`; chỉ mục `IX_reconstructions_heritage_status`, `IX_reconstructions_heritage_model_id`; khóa ngoại tới `heritages`, `heritage_models`, `users` (NO ACTION) |
| `reconstruction_events` | `reconstruction_id`, `event_id` (khóa chính ghép) | khóa ngoại tới `reconstructions` (CASCADE), `events` (NO ACTION: sự kiện là căn cứ của hồ sơ chưa xóa thì không xóa được, dịch vụ báo 422) |
| `reconstruction_materials` | `id`, `reconstruction_id`, `material_type` (`MAP`, `DRAWING`, `PHOTO`, `TEXT`), `title`, `file_url`, `source_url` (nvarchar(500) NULL), `source_name`, `license_name`, `note`, `created_at` | CHECK loại; `CK_reconstruction_materials_source` (có tệp hoặc đường dẫn nguồn) |
| `reconstruction_steps` | `id`, `reconstruction_id`, `sort_order`, `name`, `status` (`TODO`, `DOING`, `DONE`), `result_image_url`, `note`, `completed_at` | CHECK trạng thái; `CK_reconstruction_steps_completed_at` (đã xong ⇔ có thời điểm xong); UNIQUE thường `UX_reconstruction_steps_reconstruction_sort_order` |

Cột mới `heritage_models.reconstruction_id` (bigint NULL, khóa ngoại NO ACTION; UNIQUE có lọc `UX_heritage_models_reconstruction`: một mô hình là kết quả của tối đa một hồ sơ): hồ sơ đã xuất bản ra mô hình.
Quy tắc ở dịch vụ: nguồn đối chiếu và sự kiện phải của chính di sản; lần thẩm định mới nhất (ngày thẩm định muộn nhất, cùng ngày thì ghi sau) là trạng thái của sự kiện;
các bước chuyển giai đoạn xem `docs/mo-hinh-3d.md` mục 8. Tệp PDF tư liệu nằm ở thư mục kho mới `tu-lieu/` (Cloudinary lưu raw).
Kiểm thử migration trên SQL Server: `Integration/ReconstructionMigrationTests`.

Số liệu sau migration: 64 bảng, 541 cột, 118 khóa ngoại, 83 CHECK, 12 UNIQUE có lọc, 34 UNIQUE thường, 24 migration. Sơ đồ trong `docs/so-do` chưa vẽ lại.

## 24. Phần CSDL của luồng "Người duyệt hồ sơ dựng 3D và khuôn mẫu thành mô hình Three.js"

Migration `NguoiDuyetHoSoVaMoHinhKhuonMau` (17/12/2026), sau `AddThreeJsHeritageModels` (thêm `heritage_models.scene_config_json` và giá trị `THREEJS` của `file_format`). Chỉ đổi bảng `reconstructions`:

| Cột | Thay đổi |
|---|---|
| `template_key`, `template_params` | **Bỏ** (cùng CHECK `CK_reconstructions_template`): khuôn mẫu và tham số nằm ở `heritage_models.scene_config_json` của mô hình kết quả |
| `reviewed_by` (bigint NULL), `reviewed_at` (datetime2(3) NULL) | **Thêm**: người và thời điểm của quyết định duyệt gần nhất. Khóa ngoại tới `users` (NO ACTION), chỉ mục `IX_reconstructions_reviewed_by`, CHECK `CK_reconstructions_review` (cùng có hoặc cùng trống). Quy tắc khác người lập do dịch vụ kiểm |

Chuyển dữ liệu (Up): mỗi hồ sơ đã chọn khuôn mẫu mà chưa có mô hình nhận một mô hình Three.js **bản nháp** cùng khuôn mẫu, tham số; ghi công theo người lập, giấy phép "Mô hình nhóm tự dựng"; không mô hình nào tự hiện công khai.
Hồ sơ đã xóa mềm thì mô hình cũng xóa mềm; chỉ mô hình của hồ sơ đã xuất bản có `reconstruction_id`. Down dựng lại hai cột từ mô hình Three.js đang gắn, giữ các mô hình đã tạo, bỏ người duyệt; áp lại không tạo thêm mô hình.

**Thứ tự trên máy chủ.** Máy chủ đã chạy `20261217105821_AddThreeJsHeritageModels` trước năm migration của đợt góp ý hội đồng (`20261216144336` đến `20261216172113`) dù mã của chúng nhỏ hơn. EF Core áp mọi migration còn thiếu
theo thứ tự mã, nên năm migration đó rồi migration này chạy tiếp được; `Integration/ReconstructionReviewMigrationTests` dựng đúng tình huống đó với dữ liệu cũ và một mô hình Three.js đang hiển thị.

Số liệu sau migration: 64 bảng, 542 cột, 119 khóa ngoại, 83 CHECK, 12 UNIQUE có lọc, 34 UNIQUE thường, 26 migration. Sơ đồ trong `docs/so-do` chưa vẽ lại.

## 25. Phần CSDL của luồng "Thẩm định di sản và cấp phép giảng dạy"

Migration `20261227134133_AddHeritageReviews` (27/12/2026).

| Đối tượng | Nội dung |
|---|---|
| `heritages` | Thêm `content_version`, `review_status`, `submitted_at`, `submitted_by` (khóa ngoại tới `users`) |
| `heritage_reviews` | Một lượt thẩm định: di sản, phiên bản, lớp, kết quả, lý do, người và đơn vị thẩm định. UNIQUE (`heritage_id`, `version`, `kind`) |
| `heritage_teaching_approvals` | Cấp học được dùng để dạy, theo phiên bản. Khóa chính (`heritage_id`, `version`, `level`) |

Quy tắc và endpoint: [kho-di-san.md](kho-di-san.md) mục 10.

Số liệu sau migration (đếm trên SQL Server ngày 27/12/2026): 66 bảng, 567 cột, 125 khóa ngoại, 88 CHECK, 13 UNIQUE có lọc, 35 UNIQUE thường, 30 migration. `docs/so-do/dsvhvn.dbml` khớp CSDL này.
