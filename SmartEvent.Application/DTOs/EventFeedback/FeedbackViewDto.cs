using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SmartEvent.Application.DTOs.Feedback
{
    public class FeedbackViewDto
    {
        public Guid FeedbackId { get; set; }
        public int Rating { get; set; }
        public string? Comment { get; set; }
        public string UserName { get; set; } = null!;
        public string? UserAvatarUrl { get; set; } // Optional
        public DateTime CreatedAt { get; set; }
    }
}

