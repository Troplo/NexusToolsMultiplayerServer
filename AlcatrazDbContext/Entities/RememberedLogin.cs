using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Alcatraz.Context.Entities
{
    // A device that stays signed in to ctOS Mobile. It keeps "Id.secret"; only the secret's SHA-256 is stored here.
    public class RememberedLogin
    {
        [Key]
        [Column(TypeName = "varchar(36)")]
        public string Id { get; set; }

        public uint UserId { get; set; }

        [Required]
        [Column(TypeName = "varchar(64)")]
        public string SecretHash { get; set; }

        public DateTime LastUsedAt { get; set; }

        [ForeignKey("UserId")]
        public virtual User User { get; set; }
    }
}
