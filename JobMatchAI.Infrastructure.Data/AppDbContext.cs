using JobMatchAI.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace JobMatchAI.Infrastructure.Data
{
    public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
    {
        public virtual DbSet<User> Users => Set<User>();
        public virtual DbSet<Student> Students => Set<Student>();
        public virtual DbSet<Alumni> Alumni => Set<Alumni>();
        public virtual DbSet<Employer> Employers => Set<Employer>();
        public virtual DbSet<JobPosting> JobPostings => Set<JobPosting>();
        public virtual DbSet<Skill> Skills => Set<Skill>();
        public virtual DbSet<StudentSkill> StudentSkills => Set<StudentSkill>();
        public virtual DbSet<JobSkill> JobSkills => Set<JobSkill>();
        public virtual DbSet<Certification> Certifications => Set<Certification>();
        public virtual DbSet<Internship> Internships => Set<Internship>();
        public virtual DbSet<EmploymentHistory> EmploymentHistories => Set<EmploymentHistory>();
        public virtual DbSet<MatchResult> MatchResults => Set<MatchResult>();
        public virtual DbSet<PlacementRecord> PlacementRecords => Set<PlacementRecord>();
        public virtual DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
        public virtual DbSet<CandidateResume> CandidateResumes => Set<CandidateResume>();
        public virtual DbSet<CandidateSkill> CandidateSkills => Set<CandidateSkill>();

        public DbSet<RecruitmentApplication> RecruitmentApplications => Set<RecruitmentApplication>();
        public DbSet<Conversation> Conversations => Set<Conversation>();
        public DbSet<InboxMessage> InboxMessages => Set<InboxMessage>();
        public DbSet<JobApproval> JobApprovals => Set<JobApproval>();
        public DbSet<EmployerVerification> EmployerVerifications => Set<EmployerVerification>();
        public DbSet<WorkflowAudit> WorkflowAudits => Set<WorkflowAudit>();

        public DbSet<FeedPost> FeedPosts => Set<FeedPost>();
        public DbSet<FeedReaction> FeedReactions => Set<FeedReaction>();
        public DbSet<FeedComment> FeedComments => Set<FeedComment>();
        public DbSet<FeedReport> FeedReports => Set<FeedReport>();
        public DbSet<CompanyFollow> CompanyFollows => Set<CompanyFollow>();
        public virtual DbSet<AcademicRecord> AcademicRecords => Set<AcademicRecord>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<AcademicRecord>().HasIndex(x => x.StudentIdNumber).IsUnique();
            modelBuilder.Entity<FeedPost>(entity =>
            {
                entity.ToTable("feed_posts");
                entity.Property(x => x.Body).HasMaxLength(3000);
                entity.HasIndex(x => x.CreatedAt);
                entity.HasOne<User>().WithMany().HasForeignKey(x => x.AuthorUserId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne<Employer>().WithMany().HasForeignKey(x => x.EmployerId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne<JobPosting>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.SetNull);
            });
            modelBuilder.Entity<FeedReaction>(entity =>
            {
                entity.ToTable("feed_reactions");
                entity.HasKey(x => new { x.PostId, x.UserId });
                entity.HasOne<FeedPost>().WithMany().HasForeignKey(x => x.PostId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            });
            modelBuilder.Entity<FeedComment>(entity =>
            {
                entity.ToTable("feed_comments");
                entity.Property(x => x.Body).HasMaxLength(1000);
                entity.HasIndex(x => new { x.PostId, x.CreatedAt });
                entity.HasOne<FeedPost>().WithMany().HasForeignKey(x => x.PostId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne<User>().WithMany().HasForeignKey(x => x.AuthorUserId).OnDelete(DeleteBehavior.Cascade);
            });
            modelBuilder.Entity<FeedReport>(entity =>
            {
                entity.ToTable("feed_reports");
                entity.Property(x => x.Reason).HasMaxLength(500);
                entity.HasIndex(x => new { x.PostId, x.CommentId, x.ReporterUserId }).IsUnique();
                entity.HasOne<FeedPost>().WithMany().HasForeignKey(x => x.PostId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne<User>().WithMany().HasForeignKey(x => x.ReporterUserId).OnDelete(DeleteBehavior.Cascade);
            });
            modelBuilder.Entity<CompanyFollow>(entity =>
            {
                entity.ToTable("company_follows");
                entity.HasKey(x => new { x.EmployerId, x.UserId });
                entity.HasOne<Employer>().WithMany().HasForeignKey(x => x.EmployerId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            });
            modelBuilder.Entity<RecruitmentApplication>().Property(x=>x.Status).IsConcurrencyToken();
            modelBuilder.Entity<RecruitmentApplication>().HasIndex(x => new { x.CandidateUserId, x.JobId }).IsUnique();
            modelBuilder.Entity<RecruitmentApplication>().HasOne<User>().WithMany().HasForeignKey(x => x.CandidateUserId).OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<RecruitmentApplication>().HasOne<JobPosting>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<Conversation>().Property(x => x.Status).IsConcurrencyToken();
            modelBuilder.Entity<Conversation>().HasIndex(x => x.ApplicationId).IsUnique();
            modelBuilder.Entity<Conversation>().HasOne<User>().WithMany().HasForeignKey(x => x.OwnerUserId).OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<Conversation>().HasOne<RecruitmentApplication>().WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<InboxMessage>().HasOne<Conversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<InboxMessage>().HasOne<User>().WithMany().HasForeignKey(x => x.SenderUserId).OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<JobApproval>().HasKey(x => x.JobId);
            modelBuilder.Entity<JobApproval>().HasOne<JobPosting>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<EmployerVerification>().HasKey(x => x.EmployerId);
            modelBuilder.Entity<EmployerVerification>().HasOne<Employer>().WithMany().HasForeignKey(x => x.EmployerId).OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<User>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.Email).IsUnique();
            });

            modelBuilder.Entity<Student>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.StudentIdNumber).IsUnique();

                entity.HasOne(s => s.User)
                .WithOne(u => u.Student)
                .HasForeignKey<Student>(s => s.UserId)
                .OnDelete(DeleteBehavior.Cascade); 
            });

            modelBuilder.Entity<Alumni>(entity =>
            {
                entity.HasKey(e => e.Id);

                entity.HasOne(a => a.User)
                .WithOne(u => u.Alumni)
                .HasForeignKey<Alumni>(a => a.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<Employer>(entity =>
            {
                entity.HasKey(e => e.Id);

                entity.HasOne(e => e.User)
                .WithOne(u => u.Employer)
                .HasForeignKey<Employer>(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<JobPosting>(entity =>
            {
                entity.HasKey(e => e.Id);

                entity.HasOne(jp => jp.Employer)
                .WithMany(e => e.JobPostings)
                .HasForeignKey(jp => jp.EmployerId)
                .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<Skill>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.Name).IsUnique();
            });

            modelBuilder.Entity<StudentSkill>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.StudentId, e.SkillId }).IsUnique();

                entity.HasOne(ss => ss.Student)
                .WithMany(s => s.StudentSkills)
                .HasForeignKey(ss => ss.StudentId)
                .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(ss => ss.Skill)
                .WithMany(s => s.StudentSkills)
                .HasForeignKey(ss => ss.SkillId)
                .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<JobSkill>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.JobPostingId, e.SkillId }).IsUnique();

                entity.HasOne(js => js.JobPosting)
                .WithMany(jp => jp.RequiredSkills)
                .HasForeignKey(js => js.JobPostingId)
                .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(js => js.Skill)
                .WithMany(sk => sk.JobSkills)
                .HasForeignKey(js => js.SkillId)
                .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<Certification>(entity =>
            {
                entity.HasKey(e => e.Id);

                entity.HasOne(c => c.Student)
                .WithMany()
                .HasForeignKey(c => c.StudentId)
                .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<Internship>(entity =>
            {
                entity.HasKey(e => e.Id);

                entity.HasOne(i => i.Student)
                .WithMany()
                .HasForeignKey(i => i.StudentId)
                .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<EmploymentHistory>(entity =>
            {
                entity.HasKey(e => e.Id);

                entity.HasOne(eh => eh.Alumni)
                .WithMany(a => a.EmploymentHistory)
                .HasForeignKey(eh => eh.AlumniId)
                .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<MatchResult>(entity =>
            {
                entity.HasKey(e => e.Id);

                entity.HasOne(mr => mr.Student)
                .WithMany(s => s.MatchResults)
                .HasForeignKey(mr => mr.StudentId)
                .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(mr => mr.JobPosting)
                .WithMany(jp => jp.MatchResults)
                .HasForeignKey(mr => mr.JobPostingId)
                .OnDelete(DeleteBehavior.Cascade);

                entity.HasIndex(e => new { e.StudentId, e.JobPostingId }).IsUnique();
            });

            modelBuilder.Entity<PlacementRecord>(entity =>
            {
                entity.HasKey(e => e.Id);

                entity.HasOne(pr => pr.Student)
                .WithMany(s => s.PlacementRecords)
                .HasForeignKey(pr => pr.StudentId)
                .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(pr => pr.JobPosting)
                .WithMany(jp => jp.PlacementRecords)
                .HasForeignKey(pr => pr.JobPostingId)
                .OnDelete(DeleteBehavior.Cascade);

                entity.HasIndex(e => new { e.StudentId, e.JobPostingId }).IsUnique();
            });

            modelBuilder.Entity<RefreshToken>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.Token).IsUnique();

                entity.HasOne(rt => rt.User)
                .WithMany()
                .HasForeignKey(rt => rt.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<CandidateResume>(entity =>
            {
                entity.HasKey(e => e.Id);

                entity.HasMany(cr => cr.Skills)
                    .WithOne(s => s.CandidateResume)
                    .HasForeignKey(s => s.CandidateId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<CandidateSkill>(entity =>
            {
                entity.HasKey(e => e.Id);

                entity.HasOne(s => s.CandidateResume)
                    .WithMany(r => r.Skills)
                    .HasForeignKey(s => s.CandidateId)
                    .OnDelete(DeleteBehavior.Cascade);
            });
        }
    }
}
