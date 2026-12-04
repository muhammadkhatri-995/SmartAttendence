using SmartAttendance.Models;

namespace SmartAttendance.Web.Models
{
    public class Teacher : IHasUpdatedAt
    {
        public int TeacherId { get; set; }

        public string? ApplicationUserId { get; set; }
        public ApplicationUser? ApplicationUser { get; set; }

        /// <summary>The class (and therefore the CR) this teacher belongs to.</summary>
        public int? ClassRoomId { get; set; }
        public ClassRoom? ClassRoom { get; set; }

        public string FullName { get; set; } = string.Empty;

        public string? Email { get; set; }
        public string PhoneNumber { get; set; } = string.Empty;  // E.164, e.g. +923001234567
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

        public ICollection<TeacherAssignment> TeacherAssignments { get; set; } = new List<TeacherAssignment>();
    }
}