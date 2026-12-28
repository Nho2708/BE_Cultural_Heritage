using DSVHVN.Application.Common;
using DSVHVN.Application.Lessons;
using DSVHVN.Domain.Enums;
using DSVHVN.Domain.Rules;
using Microsoft.EntityFrameworkCore;

namespace DSVHVN.Application.Attempts;

/// <summary>
/// Trang học, lịch sử bài làm và tiến độ của em. Số liệu tính từ <c>attempts</c> và <c>attempt_answers</c> (cấp 1 thêm bảng ghi bài đã học xong
/// <c>lesson_completions</c>); huy hiệu và sao tính khi hiển thị. Chỉ tính lượt đã nộp hoặc hết giờ; chỉ của chính em.
/// </summary>
public sealed class StudentLearningService(IAppDbContext db, AttemptLifecycle lifecycle, AlbumService albums)
{
    public const string NeedsLessonCodeLabel = "Cần mã bài học";

    private const int OpenQuizLimit = 20;
    private const int MyLessonLimit = 20;

    /// <summary>
    /// Quiz đã phát hành của các bài học đã xuất bản của lớp em mà đợt kiểm tra của lớp em đã tới giờ mở (cả quiz, đợt đã đóng): tập để tính tiến độ.
    /// </summary>
    private IQueryable<Domain.Quizzes.Quiz> PublishedQuizzes(StudentContext student, DateTime now) =>
        db.Quizzes.Where(q => q.DeletedAt == null && (q.Status == QuizStatus.PUBLISHED || q.Status == QuizStatus.CLOSED)
                              && q.Sessions.Any(x => x.AssignedLesson!.ClassId == student.ClassId
                                                     && (x.OpenAt == null ? student.Level == 1 : x.OpenAt <= now))
                              && q.Lesson!.DeletedAt == null && q.Lesson.Status == ContentStatus.PUBLISHED);

    // ---- Trang học ----

    public async Task<StudentHomeDto> HomeAsync(Actor actor, CancellationToken ct)
    {
        var student = await StudentContext.LoadAsync(db, actor, ct);
        var now = lifecycle.Now;

        // Lượt đã quá hạn nhận bài thì chốt trước, để không hiện "làm tiếp" cho lượt đã hết.
        var open = await db.Attempts.AsNoTracking().Where(a => a.StudentId == student.Id && a.Status == AttemptStatus.IN_PROGRESS).Select(a => a.Id).ToListAsync(ct);
        foreach (var id in open) await lifecycle.ExpireIfOverdueAsync(id, student.Level, ct);

        var inProgressRaw = await db.Attempts.AsNoTracking()
            .Where(a => a.StudentId == student.Id && a.Status == AttemptStatus.IN_PROGRESS)
            .OrderBy(a => a.StartedAt)
            .Select(a => new
            {
                a.Id, a.QuizId, QuizName = a.Quiz!.Name, a.Quiz.LessonId, LessonTitle = a.Quiz.Lesson!.Title, a.StartedAt,
                a.Quiz.TimeLimitMinutes, a.QuizSession!.CloseAt,
            })
            .ToListAsync(ct);
        var inProgress = inProgressRaw.Select(a =>
        {
            var deadline = a.StartedAt is { } started
                ? AttemptRules.DeadlineOf(started, AttemptRules.EffectiveTimeLimit(student.Level, a.TimeLimitMinutes), a.CloseAt)
                : a.CloseAt;
            return new StudentInProgressDto(a.Id, a.QuizId, a.QuizName, a.LessonId, a.LessonTitle, a.StartedAt ?? now, deadline, AttemptViews.RemainingSeconds(deadline, now));
        }).ToList();

        var lessonsWithAttempts = db.Attempts.Where(a => a.StudentId == student.Id).Select(a => a.Quiz!.LessonId);
        var openedLessons = db.LessonVisits.Where(v => v.StudentId == student.Id).Select(v => v.LessonId);
        // Đợt kiểm tra của lớp em đang nhận bài (cấp 2, 3 phải đã đặt giờ) mà em chưa có lượt trong đợt.
        var needsWindow = QuizRules.RequiresOpenWindow(student.Level);
        var openQuizzes = await db.QuizSessions.AsNoTracking()
            .Where(x => x.AssignedLesson!.ClassId == student.ClassId && x.Status == QuizSessionStatus.ACTIVE
                        && x.Quiz!.DeletedAt == null && x.Quiz.Status == QuizStatus.PUBLISHED
                        && (x.OpenAt == null || x.OpenAt <= now) && (x.CloseAt == null || x.CloseAt > now)
                        && (!needsWindow || (x.OpenAt != null && x.CloseAt != null))
                        && x.Quiz.Lesson!.DeletedAt == null && x.Quiz.Lesson.Status == ContentStatus.PUBLISHED
                        && !db.Attempts.Any(a => a.QuizSessionId == x.Id && a.StudentId == student.Id))
            .OrderBy(x => x.CloseAt == null).ThenBy(x => x.CloseAt).ThenBy(x => x.QuizId)
            .Take(OpenQuizLimit)
            .Select(x => new
            {
                Id = x.QuizId, x.Quiz!.Name, x.Quiz.LessonId, LessonTitle = x.Quiz.Lesson!.Title, x.OpenAt, x.CloseAt, x.Quiz.TimeLimitMinutes,
                Questions = x.Quiz.Questions.Count, NeedsCode = !lessonsWithAttempts.Contains(x.Quiz.LessonId) && !openedLessons.Contains(x.Quiz.LessonId),
            })
            .ToListAsync(ct);

        var attempts = await db.Attempts.AsNoTracking()
            .Where(a => a.StudentId == student.Id)
            .Select(a => new { a.Id, a.QuizId, a.Quiz!.LessonId, a.Status, a.Score, a.TotalPoint, a.StartedAt, a.SubmittedAt, QuizName = a.Quiz.Name })
            .ToListAsync(ct);
        var finished = attempts.Where(a => a.Status != AttemptStatus.IN_PROGRESS).OrderByDescending(a => a.SubmittedAt).ThenByDescending(a => a.Id).ToList();

        // Bài học của em: bài em đã làm bài kiểm tra hoặc đã mở bằng mã, kể cả bài chưa có bài kiểm tra. Bài chỉ mở mà nay không còn xuất bản thì thôi không hiện.
        var visits = await db.LessonVisits.AsNoTracking().Where(v => v.StudentId == student.Id).Select(v => new { v.LessonId, v.LastOpenedAt }).ToListAsync(ct);
        var lessonIds = attempts.Select(a => a.LessonId).Concat(visits.Select(v => v.LessonId)).Distinct().ToList();
        var lessons = await db.Lessons.AsNoTracking().Where(l => lessonIds.Contains(l.Id) && l.DeletedAt == null)
            .Select(l => new { l.Id, l.Title, l.Status,
                AccessCode = db.AssignedLessons.Where(a => a.PlannedLesson!.LessonId == l.Id && a.ClassId == student.ClassId).Select(a => a.AccessCode).FirstOrDefault(),
                Published = db.Quizzes.Count(q => q.LessonId == l.Id && q.DeletedAt == null && (q.Status == QuizStatus.PUBLISHED || q.Status == QuizStatus.CLOSED)) })
            .ToListAsync(ct);
        var myLessons = lessons
            .Where(l => l.Status == ContentStatus.PUBLISHED || attempts.Any(a => a.LessonId == l.Id))
            .Select(l => new StudentLessonRefDto(
                l.Id, l.Title, l.AccessCode,
                finished.Where(a => a.LessonId == l.Id).Select(a => a.QuizId).Distinct().Count(), l.Published,
                attempts.Where(a => a.LessonId == l.Id).Select(a => a.SubmittedAt ?? a.StartedAt)
                    .Concat(visits.Where(v => v.LessonId == l.Id).Select(v => (DateTime?)v.LastOpenedAt)).Max()))
            .OrderByDescending(l => l.LastAttemptAt).ThenBy(l => l.LessonId)
            .Take(MyLessonLimit).ToList();

        var recentBadges = finished.Take(AttemptRules.RecentBadgeLimit)
            .SelectMany(a => AttemptRules.AttemptBadges(a.Status, a.Score, a.TotalPoint)
                .Select(code => new StudentRecentBadgeDto(code, AttemptRules.BadgeName(code), a.Id, a.QuizName, a.SubmittedAt)))
            .Take(AttemptRules.RecentBadgeLimit).ToList();

        int? totalStars = student.Level == 1 ? finished.Sum(a => AttemptRules.Stars(a.Score ?? 0m, a.TotalPoint ?? 0m)) : null;

        var submittedDates = finished.Where(a => a.SubmittedAt != null).Select(a => a.SubmittedAt!.Value).ToList();
        int? streakDays = AttemptRules.StreakDays(submittedDates, now);

        // Bài đã giao cho lớp theo thứ tự kế hoạch, kèm trạng thái khóa (mọi cấp).
        var plan = await StudentLessonAccess.ForClassAsync(db, student.Id, student.ClassId, now, ct);

        // Cấp 1: bài thầy cô đã giao cho lớp hiện thẳng trên con đường, số thẻ album và lời cổ vũ theo bài chưa xong.
        IReadOnlyList<StudentClassLessonDto> classLessons = [];
        int? albumCollected = null, albumTotal = null;
        string? cheer = null;
        if (student.Level == 1)
        {
            classLessons = await ClassLessonsAsync(student, plan, ct);
            var album = await albums.LoadAsync(student, ct);
            albumCollected = album.Collected;
            albumTotal = album.Total;
            cheer = AttemptRules.LevelOneCheer(totalStars ?? 0, inProgress.Count > 0, classLessons.FirstOrDefault(l => !l.Completed)?.Title, classLessons.Count > 0);
        }

        return new StudentHomeDto(
            student.Id, student.StudentCode, student.FullName, student.ClassName, student.Grade, student.Level, student.LevelName,
            LessonFrames.For(student.Level).Layout, student.TeacherName, totalStars, inProgress,
            openQuizzes.Select(q => new StudentOpenQuizDto(
                q.Id, q.Name, q.LessonId, q.LessonTitle, q.OpenAt, q.CloseAt, AttemptRules.EffectiveTimeLimit(student.Level, q.TimeLimitMinutes),
                q.Questions, q.NeedsCode && student.Level != 1, q.NeedsCode && student.Level != 1 ? NeedsLessonCodeLabel : null)).ToList(),
            myLessons, recentBadges, classLessons, albumCollected, albumTotal, streakDays, cheer, PlanLessonsOf(plan, student.Level));
    }

    /// <summary>Danh sách bài theo kế hoạch cho trang học và tiến độ; mã bài chỉ hiện khi em đã mở bài hoặc học cấp 1.</summary>
    private static List<StudentPlanLessonDto> PlanLessonsOf(IEnumerable<ClassPlanLesson> plan, int level) =>
        plan.Select(p => new StudentPlanLessonDto(
            p.LessonId, p.Title, level == 1 || p.Opened ? p.AccessCode : null, p.SortOrder, p.RequiresPrevious, p.Completed, p.Locked,
            p.Locked ? p.PreviousLessonTitle : null, p.OpenAt, p.DueAt, p.NotOpenYet)).ToList();

    /// <summary>
    /// Cấp 1: các bài Đã xuất bản, chưa xóa đã giao cho lớp em theo thứ tự kế hoạch dạy học, tối đa 30 bài cuối. Mỗi bài kèm ảnh và tên di sản, trạng thái khóa,
    /// số bài chơi đã phát hành và em đã nộp, số sao cao nhất và đã xong chưa.
    /// </summary>
    private async Task<IReadOnlyList<StudentClassLessonDto>> ClassLessonsAsync(StudentContext student, IReadOnlyList<ClassPlanLesson> plan, CancellationToken ct)
    {
        var lessons = plan.DistinctBy(p => p.LessonId).TakeLast(AlbumRules.ClassLessonLimit)
            .Select(p => new { Id = p.LessonId, p.Title, p.AccessCode, p.CreatedAt, p.Locked, p.PreviousLessonTitle, p.NotOpenYet })
            .ToList();
        if (lessons.Count == 0) return [];
        var lessonIds = lessons.Select(l => l.Id).ToList();

        var heritages = await db.LessonHeritages.AsNoTracking()
            .Where(lh => lessonIds.Contains(lh.LessonId) && lh.Heritage!.DeletedAt == null && lh.Heritage.Status == ContentStatus.PUBLISHED)
            .OrderBy(lh => lh.HeritageId)
            .Select(lh => new { lh.LessonId, lh.Heritage!.Name, lh.Heritage.ThumbnailUrl })
            .ToListAsync(ct);
        var quizIds = await db.Quizzes.AsNoTracking()
            .Where(q => lessonIds.Contains(q.LessonId) && q.DeletedAt == null && (q.Status == QuizStatus.PUBLISHED || q.Status == QuizStatus.CLOSED))
            .Select(q => new { q.Id, q.LessonId })
            .ToListAsync(ct);
        var submitted = await db.Attempts.AsNoTracking()
            .Where(a => a.StudentId == student.Id && a.Status != AttemptStatus.IN_PROGRESS && lessonIds.Contains(a.Quiz!.LessonId))
            .Select(a => new { a.QuizId, a.Quiz!.LessonId, a.Score, a.TotalPoint })
            .ToListAsync(ct);
        var completed = (await db.LessonCompletions.AsNoTracking()
            .Where(c => c.StudentId == student.Id && lessonIds.Contains(c.LessonId)).Select(c => c.LessonId).ToListAsync(ct)).ToHashSet();

        return lessons.Select(l =>
        {
            var own = heritages.Where(h => h.LessonId == l.Id).ToList();
            var published = quizIds.Where(q => q.LessonId == l.Id).Select(q => q.Id).ToHashSet();
            var attempts = submitted.Where(a => published.Contains(a.QuizId)).ToList();
            var done = attempts.Select(a => a.QuizId).Distinct().Count();
            int? stars = attempts.Count == 0 ? null : attempts.Max(a => AttemptRules.Stars(a.Score ?? 0m, a.TotalPoint ?? 0m));
            return new StudentClassLessonDto(
                l.Id, l.Title, l.AccessCode ?? string.Empty, l.CreatedAt, own.Select(h => h.ThumbnailUrl).FirstOrDefault(),
                own.Select(h => h.Name ?? string.Empty).Take(AlbumRules.HeritageNamesPerLesson).ToList(), published.Count, done, stars,
                AttemptRules.IsLessonCompleted(completed.Contains(l.Id), published.Count, done),
                l.Locked, l.Locked ? l.PreviousLessonTitle : null, l.NotOpenYet);
        }).ToList();
    }

    // ---- Lịch sử bài làm ----

    /// <summary>Các lượt đã nộp của em, mới nhất trước. Cấp 1 hiện sao thay điểm.</summary>
    public async Task<PagedResult<StudentAttemptRowDto>> HistoryAsync(Actor actor, int? page, int? pageSize, CancellationToken ct)
    {
        var student = await StudentContext.LoadAsync(db, actor, ct);
        var query = db.Attempts.AsNoTracking()
            .Where(a => a.StudentId == student.Id && a.Status != AttemptStatus.IN_PROGRESS)
            .OrderByDescending(a => a.SubmittedAt).ThenByDescending(a => a.Id)
            .Select(a => new
            {
                a.Id, a.QuizId, QuizName = a.Quiz!.Name, a.Quiz.LessonId, LessonTitle = a.Quiz.Lesson!.Title, a.Status, a.SubmittedAt, a.Score, a.TotalPoint,
            });
        var paged = await query.ToPagedAsync(page, pageSize, ct);

        var rows = paged.Items.Select(a =>
        {
            var score = a.Score ?? 0m;
            var total = a.TotalPoint ?? 0m;
            return new StudentAttemptRowDto(
                a.Id, a.QuizId, a.QuizName, a.LessonId, a.LessonTitle, a.Status!.Value, AttemptRules.StatusLabel(a.Status), a.SubmittedAt,
                student.Level == 1 ? AttemptRules.Stars(score, total) : null,
                student.Level == 1 ? null : score, student.Level == 1 ? null : total, student.Level == 1 ? null : AttemptRules.Percent(score, total),
                AttemptRules.AttemptBadges(a.Status, a.Score, a.TotalPoint).Select(AttemptResultService.Badge).ToList());
        }).ToList();
        return new PagedResult<StudentAttemptRowDto>(rows, paged.Page, paged.PageSize, paged.TotalItems, paged.TotalPages);
    }

    // ---- Tiến độ ----

    public async Task<StudentProgressDto> ProgressAsync(Actor actor, CancellationToken ct)
    {
        var student = await StudentContext.LoadAsync(db, actor, ct);
        var now = lifecycle.Now;

        var published = await PublishedQuizzes(student, now).AsNoTracking().Select(q => new { q.Id, q.LessonId }).ToListAsync(ct);
        var finished = await db.Attempts.AsNoTracking()
            .Where(a => a.StudentId == student.Id && a.Status != AttemptStatus.IN_PROGRESS)
            .OrderBy(a => a.SubmittedAt).ThenBy(a => a.Id)
            .Select(a => new { a.Id, a.QuizId, a.Status, a.Score, a.TotalPoint, a.SubmittedAt })
            .ToListAsync(ct);
        var finishedQuizIds = finished.Select(a => a.QuizId).ToHashSet();

        var submitted = published.Count(q => finishedQuizIds.Contains(q.Id));
        var byLesson = published.GroupBy(q => q.LessonId).ToList();
        var completed = byLesson.Count(g => g.All(q => finishedQuizIds.Contains(q.Id)));

        var mastery = await db.AttemptAnswers.AsNoTracking()
            .Where(a => a.Attempt!.StudentId == student.Id && a.Attempt.Status != AttemptStatus.IN_PROGRESS)
            .GroupBy(a => a.Question!.HeritageId)
            .Select(g => new { HeritageId = g.Key, Answered = g.Count(), Correct = g.Count(x => x.IsCorrect) })
            .ToListAsync(ct);
        var ids = mastery.Select(m => m.HeritageId).ToList();
        // Đường dẫn chỉ có khi di sản còn xuất bản, để tab Thành thạo không dẫn tới trang không tìm thấy.
        var heritages = await db.Heritages.AsNoTracking().Where(h => ids.Contains(h.Id))
            .Select(h => new { h.Id, h.Name, Slug = h.Status == ContentStatus.PUBLISHED && h.DeletedAt == null ? h.Slug : null })
            .ToDictionaryAsync(h => h.Id, ct);
        var masteryRows = mastery.Select(m =>
            {
                var level = AttemptRules.MasteryOf(m.Correct, m.Answered);
                var heritage = heritages.GetValueOrDefault(m.HeritageId);
                return new StudentMasteryDto(
                    m.HeritageId, heritage?.Name, m.Answered, m.Correct,
                    student.Level == 1 ? null : AttemptRules.RatePercent(m.Correct, m.Answered), level, AttemptRules.MasteryLabel(level), AttemptRules.MasteryStars(level), heritage?.Slug);
            })
            .OrderBy(m => m.Name).ThenBy(m => m.HeritageId).ToList();

        var earned = new List<StudentEarnedBadgeDto>();
        var perAttempt = finished.Select(a => (a.Id, a.SubmittedAt, Badges: AttemptRules.AttemptBadges(a.Status, a.Score, a.TotalPoint))).ToList();
        foreach (var code in new[] { BadgeCode.PERFECT_SCORE, BadgeCode.EXCELLENT, BadgeCode.ON_TIME })
        {
            var hits = perAttempt.Where(a => a.Badges.Contains(code)).ToList();
            if (hits.Count == 0) continue;
            var last = hits[^1];
            earned.Add(new StudentEarnedBadgeDto(code, AttemptRules.BadgeName(code), AttemptRules.BadgeDescription(code), hits.Count, last.SubmittedAt, last.Id));
        }
        if (AttemptRules.HasPerseverance(finished.Count))
        {
            var fifth = finished[AttemptRules.PerseveranceAttempts - 1];
            earned.Add(new StudentEarnedBadgeDto(BadgeCode.PERSEVERANCE, AttemptRules.BadgeName(BadgeCode.PERSEVERANCE),
                AttemptRules.BadgeDescription(BadgeCode.PERSEVERANCE), 1, fifth.SubmittedAt, fifth.Id));
        }

        int? totalStars = student.Level == 1 ? finished.Sum(a => AttemptRules.Stars(a.Score ?? 0m, a.TotalPoint ?? 0m)) : null;
        var percent = published.Count == 0 ? 0m : Math.Round(submitted * 100m / published.Count, 1, MidpointRounding.AwayFromZero);
        var plan = await StudentLessonAccess.ForClassAsync(db, student.Id, student.ClassId, now, ct);
        return new StudentProgressDto(
            student.Level, student.LevelName, submitted, published.Count, percent, completed, byLesson.Count, finished.Count, totalStars, masteryRows, earned,
            PlanLessonsOf(plan, student.Level));
    }
}
