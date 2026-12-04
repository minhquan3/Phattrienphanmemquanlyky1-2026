
using DemoMVC.Models;
using DemoMVC.Models.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;

namespace DemoMVC.Data
{
    public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
    {
        public ApplicationDbContext(
            DbContextOptions<ApplicationDbContext> options)
            : base(options)
        {
        }

        // Bảng sinh viên
        public DbSet<Student> Students { get; set; }

        // Bảng khoa
        public DbSet<Department> Departments { get; set; }
        public DbSet<Permission> Permissions { get; set; }
        public DbSet<RolePermission> RolePermissions { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // Quan hệ khóa ngoại giữa Sinh viên và Khoa
            modelBuilder.Entity<Student>()
                .HasOne(s => s.Department)
                .WithMany(d => d.Students)
                .HasForeignKey(s => s.DepartmentId)
                .OnDelete(DeleteBehavior.Restrict);

            // Mã sinh viên không được trùng nhau
            modelBuilder.Entity<Student>()
                .Property(s => s.StudentCode)
                .HasMaxLength(10)
                .IsRequired();

            modelBuilder.Entity<Student>()
                .HasIndex(s => s.StudentCode)
                .IsUnique();

            modelBuilder.Entity<Permission>(entity =>
            {
                entity.HasKey(permission => permission.Key);
                entity.Property(permission => permission.Key)
                    .HasMaxLength(128);
                entity.Property(permission => permission.Name)
                    .HasMaxLength(150)
                    .IsRequired();
                entity.Property(permission => permission.Description)
                    .HasMaxLength(400)
                    .IsRequired();
            });

            modelBuilder.Entity<RolePermission>(entity =>
            {
                entity.HasKey(rolePermission => new
                {
                    rolePermission.RoleId,
                    rolePermission.PermissionKey
                });

                entity.HasOne(rolePermission => rolePermission.Role)
                    .WithMany()
                    .HasForeignKey(rolePermission => rolePermission.RoleId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(rolePermission => rolePermission.Permission)
                    .WithMany(permission => permission.RolePermissions)
                    .HasForeignKey(rolePermission => rolePermission.PermissionKey)
                    .OnDelete(DeleteBehavior.Cascade);
            });
        }
    }
}


