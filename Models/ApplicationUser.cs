using Microsoft.AspNetCore.Identity;
using SmartAttendance.Web.Models;

namespace SmartAttendance.Models
{
    public class ApplicationUser : IdentityUser
    {
        public string FullName { get; set; } = string.Empty;
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        /// <summary>Optional one-to-one link. Admins and CRs have no teacher profile.</summary>
        public Teacher? TeacherProfile { get; set; }

        /// <summary>Set only for class representatives: the one class this account belongs to.</summary>
        public int? ClassRoomId { get; set; }
        public ClassRoom? ClassRoom { get; set; }

        /// <summary>Seat 1 or 2 within the class. Null when the account is not an active CR.</summary>
        public int? CrSlot { get; set; }
    }
}