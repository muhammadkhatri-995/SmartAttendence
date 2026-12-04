using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Microsoft.AspNetCore.Mvc.Rendering;
using SmartAttendance.Models;
using SmartAttendance.Web.Data;
using SmartAttendance.Web.Infrastructure;
using SmartAttendance.Web.Models;
using SmartAttendance.Web.Services.Interfaces;
using SmartAttendance.Web.ViewModels;

namespace SmartAttendance.Web.Controllers;

[Authorize(Roles = Roles.ClassRep)]
public class AttendanceController : BaseController
{
    private const int PageSize = 15;

    private readonly AppDbContext _db;
    private readonly IInstitutionClock _clock;
    private readonly ILogger<AttendanceController> _logger;

    public AttendanceController(AppDbContext db, IInstitutionClock clock, ILogger<AttendanceController> logger)
    {
        _db = db;
        _clock = clock;
        _logger = logger;
    }

    protected override bool RequiresClass => true;

    // ---------- Today's lectures ----------
    [HttpGet]
    public async Task<IActionResult> Index(DateOnly? date, CancellationToken ct)
    {
        var today = await _clock.TodayAsync(ct);
        var d = date ?? today;
        if (d > today) d = today;

        var cls = await _db.FindActiveClassAsync(ClassId, ct);
        if (cls is null) return ClassUnavailable();

        var dow = d.DayOfWeek;
        var slots = await _db.TimetableSlots.AsNoTracking()
            .Where(s => s.DayOfWeek == dow && s.IsActive &&
                        s.TeacherAssignment.ClassRoomId == cls.ClassRoomId && s.TeacherAssignment.IsActive)
            .OrderBy(s => s.StartTime)
            .Select(s => new SlotCard
            {
                AssignmentId = s.TeacherAssignmentId,
                Start = s.StartTime,
                Subject = s.TeacherAssignment.Subject.SubjectName,
                Teacher = s.TeacherAssignment.Teacher.FullName,
                SessionId = s.TeacherAssignment.AttendanceSessions
                    .Where(x => x.AttendanceDate == d)
                    .Select(x => (int?)x.AttendanceSessionId)
                    .FirstOrDefault()
            })
            .ToListAsync(ct);

        return View(new AttendanceIndexViewModel { Date = d, Today = today, Class = cls, Slots = slots });
    }

    // ---------- Mark ----------
    [HttpGet]
    public async Task<IActionResult> Mark(int assignmentId, DateOnly date, CancellationToken ct)
    {
        var today = await _clock.TodayAsync(ct);
        if (date > today)
        {
            SetError("You cannot take attendance for a future date.");
            return RedirectToAction(nameof(Index));
        }

        var a = await _db.TeacherAssignments.AsNoTracking()
            .Where(x => x.TeacherAssignmentId == assignmentId && x.IsActive &&
                        x.ClassRoomId == ClassId && x.ClassRoom.IsActive)
            .Select(x => new
            {
                x.ClassRoomId,
                x.ClassRoom.ClassName,
                x.ClassRoom.Section,
                Subject = x.Subject.SubjectName,
                Teacher = x.Teacher.FullName
            })
            .FirstOrDefaultAsync(ct);
        if (a is null) return NotFound();

        var absentIds = (await _db.AttendanceRecords.AsNoTracking()
                .Where(r => r.AttendanceSession.TeacherAssignmentId == assignmentId &&
                            r.AttendanceSession.AttendanceDate == date && !r.IsPresent)
                .Select(r => r.StudentId).ToListAsync(ct)).ToHashSet();

        var hasSession = await _db.AttendanceSessions
            .AnyAsync(s => s.TeacherAssignmentId == assignmentId && s.AttendanceDate == date, ct);

        var students = await _db.Students.AsNoTracking()
            .Where(s => s.ClassRoomId == a.ClassRoomId && s.IsActive)
            .OrderBy(s => s.RollNumber.Length).ThenBy(s => s.RollNumber)
            .Select(s => new MarkStudent { Id = s.StudentId, Roll = s.RollNumber, Name = s.FullName })
            .ToListAsync(ct);

        foreach (var s in students) s.IsAbsent = absentIds.Contains(s.Id);

        return View(new MarkViewModel
        {
            AssignmentId = assignmentId,
            Date = date,
            ClassLabel = $"{a.ClassName} - {a.Section}",
            Subject = a.Subject,
            Teacher = a.Teacher,
            IsEdit = hasSession,
            Students = students
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Mark(int assignmentId, DateOnly date, List<int>? absentIds, CancellationToken ct)
    {
        var today = await _clock.TodayAsync(ct);
        if (date > today)
        {
            SetError("You cannot take attendance for a future date.");
            return RedirectToAction(nameof(Index));
        }

        var assignment = await _db.TeacherAssignments.AsNoTracking()
            .FirstOrDefaultAsync(x => x.TeacherAssignmentId == assignmentId && x.IsActive &&
                                      x.ClassRoomId == ClassId && x.ClassRoom.IsActive, ct);
        if (assignment is null) return NotFound();

        // Only students of this class count; ids from the browser are never trusted.
        var students = await _db.Students
            .Where(s => s.ClassRoomId == assignment.ClassRoomId && s.IsActive)
            .ToListAsync(ct);

        if (students.Count == 0)
        {
            SetError("This class has no active students.");
            return RedirectToAction(nameof(Index), new { date = date.ToString("yyyy-MM-dd") });
        }

        var absent = (absentIds ?? new List<int>()).ToHashSet();

        var session = await _db.AttendanceSessions.Include(s => s.Records)
            .FirstOrDefaultAsync(s => s.TeacherAssignmentId == assignmentId && s.AttendanceDate == date, ct);

        var now = DateTime.UtcNow;
        if (session is null)
        {
            session = new AttendanceSession
            {
                TeacherAssignmentId = assignmentId,
                AttendanceDate = date,
                CreatedByUserId = User.GetUserId()
            };
            _db.AttendanceSessions.Add(session);
        }

        session.Status = AttendanceStatus.Submitted;
        session.SubmittedAt = now;

        var existing = session.Records.ToDictionary(r => r.StudentId);
        foreach (var st in students)
        {
            var present = !absent.Contains(st.StudentId);
            if (existing.TryGetValue(st.StudentId, out var rec))
            {
                rec.IsPresent = present;
                rec.MarkedAt = now;
            }
            else
            {
                session.Records.Add(new AttendanceRecord { StudentId = st.StudentId, IsPresent = present, MarkedAt = now });
            }
        }

        try
        {
            // One SaveChanges is a single database transaction: all records or none.
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            _logger.LogError(ex, "Saving attendance failed for assignment {AssignmentId}", assignmentId);
            SetError("Could not save attendance. Please try again.");
            return RedirectToAction(nameof(Index), new { date = date.ToString("yyyy-MM-dd") });
        }

        SetSuccess("Attendance saved.");
        return RedirectToAction(nameof(Result), new { id = session.AttendanceSessionId });
    }

    // ---------- Result + WhatsApp ----------
    [HttpGet]
    public async Task<IActionResult> Result(int id, CancellationToken ct)
    {
        var s = await _db.AttendanceSessions.AsNoTracking()
            .Where(x => x.AttendanceSessionId == id && x.TeacherAssignment.ClassRoomId == ClassId)
            .Select(x => new
            {
                x.AttendanceDate,
                x.TeacherAssignmentId,
                x.TeacherAssignment.ClassRoom.ClassName,
                x.TeacherAssignment.ClassRoom.Section,
                Subject = x.TeacherAssignment.Subject.SubjectName,
                Teacher = x.TeacherAssignment.Teacher.FullName,
                Phone = x.TeacherAssignment.Teacher.PhoneNumber
            })
            .FirstOrDefaultAsync(ct);
        if (s is null) return NotFound();

        var records = await _db.AttendanceRecords.AsNoTracking()
            .Where(r => r.AttendanceSessionId == id)
            .Select(r => new { r.Student.RollNumber, r.IsPresent })
            .ToListAsync(ct);

        var classLabel = $"{s.ClassName} - {s.Section}";
        var absentRolls = records.Where(r => !r.IsPresent).Select(r => r.RollNumber).ToList();
        var present = records.Count(r => r.IsPresent);
        var message = AttendanceMessage.Build(classLabel, s.Subject, s.AttendanceDate, records.Count, present, absentRolls);

        return View(new AttendanceResultViewModel
        {
            AssignmentId = s.TeacherAssignmentId,
            Date = s.AttendanceDate,
            ClassLabel = classLabel,
            Subject = s.Subject,
            Teacher = s.Teacher,
            Total = records.Count,
            Present = present,
            AbsentRolls = absentRolls.OrderBy(r => r.Length).ThenBy(r => r, StringComparer.Ordinal).ToList(),
            Message = message,
            WhatsAppUrl = AttendanceMessage.WhatsAppUrl(s.Phone, message)
        });
    }

    // ---------- History ----------
    [HttpGet]
    public async Task<IActionResult> History(int? subjectId, int page = 1, CancellationToken ct = default)
    {
        // Only subjects assigned to this CR's class are offered in the filter.
        var subjects = await _db.TeacherAssignments.AsNoTracking()
            .Where(a => a.ClassRoomId == ClassId)
            .Select(a => new
            {
                a.SubjectId,
                a.Subject.SubjectCode,
                a.Subject.SubjectName
            })
            .Distinct()
            .OrderBy(s => s.SubjectName)
            .ToListAsync(ct);

        ViewBag.Subjects = subjects.Select(s => new SelectListItem
        {
            Value = s.SubjectId.ToString(),
            Text = $"{s.SubjectCode} - {s.SubjectName}",
            Selected = subjectId == s.SubjectId
        }).ToList();
        ViewBag.SelectedSubjectId = subjectId;

        var query = _db.AttendanceSessions.AsNoTracking()
            .Where(s => s.Status == AttendanceStatus.Submitted &&
                        s.TeacherAssignment.ClassRoomId == ClassId);

        if (subjectId.HasValue)
        {
            query = query.Where(s => s.TeacherAssignment.SubjectId == subjectId.Value);
        }

        var rows = query
            .OrderByDescending(s => s.AttendanceDate)
            .ThenByDescending(s => s.SubmittedAt)
            .Select(s => new HistoryRow
            {
                Id = s.AttendanceSessionId,
                Date = s.AttendanceDate,
                Subject = s.TeacherAssignment.Subject.SubjectName,
                Teacher = s.TeacherAssignment.Teacher.FullName,
                Present = s.Records.Count(r => r.IsPresent),
                Absent = s.Records.Count(r => !r.IsPresent)
            });

        return View(await PagedResult<HistoryRow>.CreateAsync(rows, page, PageSize, ct));
    }

    // ---------- Subject attendance export ----------
    // Shared export query: the class ID always comes from the signed-in CR account.
    private sealed class SubjectAttendanceExportRow
    {
        public DateOnly Date { get; init; }
        public string RollNumber { get; init; } = string.Empty;
        public string StudentName { get; init; } = string.Empty;
        public string TeacherName { get; init; } = string.Empty;
        public bool IsPresent { get; init; }
    }

    private async Task<(string SubjectName, string ClassLabel, List<SubjectAttendanceExportRow> Rows)?>
        LoadSubjectAttendanceForExportAsync(int subjectId, CancellationToken ct)
    {
        var assignment = await _db.TeacherAssignments.AsNoTracking()
            .Where(a => a.ClassRoomId == ClassId && a.SubjectId == subjectId)
            .Select(a => new
            {
                SubjectName = a.Subject.SubjectName,
                a.ClassRoom.ClassName,
                a.ClassRoom.Section
            })
            .FirstOrDefaultAsync(ct);

        if (assignment is null)
            return null;

        var rows = await _db.AttendanceRecords.AsNoTracking()
            .Where(r => r.AttendanceSession.Status == AttendanceStatus.Submitted &&
                        r.AttendanceSession.TeacherAssignment.ClassRoomId == ClassId &&
                        r.AttendanceSession.TeacherAssignment.SubjectId == subjectId)
            .OrderBy(r => r.AttendanceSession.AttendanceDate)
            .ThenBy(r => r.Student.RollNumber)
            .Select(r => new SubjectAttendanceExportRow
            {
                Date = r.AttendanceSession.AttendanceDate,
                RollNumber = r.Student.RollNumber,
                StudentName = r.Student.FullName,
                TeacherName = r.AttendanceSession.TeacherAssignment.Teacher.FullName,
                IsPresent = r.IsPresent
            })
            .ToListAsync(ct);

        return (assignment.SubjectName,
            $"{assignment.ClassName} - {assignment.Section}", rows);
    }

    [HttpGet]
    public async Task<IActionResult> ExportSubjectExcel(int subjectId, CancellationToken ct)
    {
        var report = await LoadSubjectAttendanceForExportAsync(subjectId, ct);
        if (report is null)
            return NotFound();

        var data = report.Value;
        if (data.Rows.Count == 0)
        {
            SetWarning("There are no submitted attendance records for this subject yet.");
            return RedirectToAction(nameof(History), new { subjectId });
        }

        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Attendance");

        sheet.Cell(1, 1).Value = "Subject";
        sheet.Cell(1, 2).Value = data.SubjectName;
        sheet.Cell(2, 1).Value = "Class";
        sheet.Cell(2, 2).Value = data.ClassLabel;
        sheet.Cell(3, 1).Value = "Generated";
        sheet.Cell(3, 2).Value = DateTime.Now;
        sheet.Cell(3, 2).Style.DateFormat.Format = "dd MMM yyyy HH:mm";

        sheet.Cell(5, 1).Value = "Date";
        sheet.Cell(5, 2).Value = "Roll Number";
        sheet.Cell(5, 3).Value = "Student Name";
        sheet.Cell(5, 4).Value = "Teacher";
        sheet.Cell(5, 5).Value = "Status";

        var header = sheet.Range(5, 1, 5, 5);
        header.Style.Font.Bold = true;
        header.Style.Fill.BackgroundColor = XLColor.LightGray;

        var rowNumber = 6;
        foreach (var item in data.Rows)
        {
            sheet.Cell(rowNumber, 1).Value = item.Date.ToDateTime(TimeOnly.MinValue);
            sheet.Cell(rowNumber, 1).Style.DateFormat.Format = "dd MMM yyyy";
            sheet.Cell(rowNumber, 2).Value = item.RollNumber;
            sheet.Cell(rowNumber, 3).Value = item.StudentName;
            sheet.Cell(rowNumber, 4).Value = item.TeacherName;
            sheet.Cell(rowNumber, 5).Value = item.IsPresent ? "Present" : "Absent";
            rowNumber++;
        }

        sheet.Columns(1, 5).AdjustToContents();
        sheet.SheetView.FreezeRows(5);
        sheet.Range(5, 1, rowNumber - 1, 5).SetAutoFilter();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);

        var safeSubject = string.Concat(data.SubjectName
            .Where(ch => !Path.GetInvalidFileNameChars().Contains(ch))).Trim();
        return File(stream.ToArray(),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"Attendance_{safeSubject}_{subjectId}.xlsx");
    }

    [HttpGet]
    public async Task<IActionResult> ExportSubjectPdf(int subjectId, CancellationToken ct)
    {
        var report = await LoadSubjectAttendanceForExportAsync(subjectId, ct);
        if (report is null)
            return NotFound();

        var data = report.Value;
        if (data.Rows.Count == 0)
        {
            SetWarning("There are no submitted attendance records for this subject yet.");
            return RedirectToAction(nameof(History), new { subjectId });
        }

        QuestPDF.Settings.License = LicenseType.Community;

        var pdf = Document.Create(document =>
        {
            document.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(28);
                page.DefaultTextStyle(style => style.FontSize(9));

                page.Header().Column(column =>
                {
                    column.Item().Text(data.SubjectName).FontSize(20).Bold();
                    column.Item().Text($"Attendance Report | {data.ClassLabel}");
                    column.Item().Text($"Generated: {DateTime.Now:dd MMM yyyy HH:mm}");
                });

                page.Content().PaddingTop(16).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.RelativeColumn(1.2f);
                        columns.RelativeColumn(1.2f);
                        columns.RelativeColumn(2.2f);
                        columns.RelativeColumn(2f);
                        columns.RelativeColumn(1f);
                    });

                    table.Header(header =>
                    {
                        header.Cell().Element(ExportHeaderCell).Text("Date");
                        header.Cell().Element(ExportHeaderCell).Text("Roll Number");
                        header.Cell().Element(ExportHeaderCell).Text("Student Name");
                        header.Cell().Element(ExportHeaderCell).Text("Teacher");
                        header.Cell().Element(ExportHeaderCell).Text("Status");
                    });

                    foreach (var item in data.Rows)
                    {
                        table.Cell().Element(ExportBodyCell).Text(item.Date.ToString("dd MMM yyyy"));
                        table.Cell().Element(ExportBodyCell).Text(item.RollNumber);
                        table.Cell().Element(ExportBodyCell).Text(item.StudentName);
                        table.Cell().Element(ExportBodyCell).Text(item.TeacherName);
                        table.Cell().Element(ExportBodyCell)
                            .Text(item.IsPresent ? "Present" : "Absent");
                    }
                });

                page.Footer().AlignCenter().Text(text =>
                {
                    text.Span("Page ");
                    text.CurrentPageNumber();
                    text.Span(" of ");
                    text.TotalPages();
                });
            });
        }).GeneratePdf();

        var safeSubject = string.Concat(data.SubjectName
            .Where(ch => !Path.GetInvalidFileNameChars().Contains(ch))).Trim();
        return File(pdf, "application/pdf", $"Attendance_{safeSubject}_{subjectId}.pdf");
    }

    private static IContainer ExportHeaderCell(IContainer container)
    {
        return container.Background(Colors.Grey.Lighten2)
            .Padding(5).DefaultTextStyle(style => style.SemiBold());
    }

    private static IContainer ExportBodyCell(IContainer container)
    {
        return container.BorderBottom(1)
            .BorderColor(Colors.Grey.Lighten2).Padding(5);
    }
}