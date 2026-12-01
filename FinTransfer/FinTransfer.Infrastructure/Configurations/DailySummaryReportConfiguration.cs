using FinTransfer.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FinTransfer.Infrastructure.Configurations;

public sealed class DailySummaryReportConfiguration : IEntityTypeConfiguration<DailySummaryReport>
{
    public void Configure(EntityTypeBuilder<DailySummaryReport> builder)
    {
        builder.ToTable("DailySummaryReports");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.ReportDate)
            .HasColumnType("date")
            .IsRequired();

        builder.Property(x => x.Currency)
            .HasMaxLength(3)
            .IsRequired();

        builder.Property(x => x.TotalTransactionCount)
            .IsRequired();

        builder.Property(x => x.TotalDepositAmount)
            .HasPrecision(18, 2)
            .IsRequired();

        builder.Property(x => x.TotalWithdrawalAmount)
            .HasPrecision(18, 2)
            .IsRequired();

        builder.Property(x => x.TotalTransferAmount)
            .HasPrecision(18, 2)
            .IsRequired();

        builder.Property(x => x.PeriodStartUtc)
            .IsRequired();

        builder.Property(x => x.PeriodEndUtc)
            .IsRequired();

        builder.Property(x => x.IsEmailSent)
            .HasDefaultValue(false)
            .IsRequired();

        builder.Property(x => x.CreatedAt)
            .IsRequired();

        builder.HasIndex(x => new { x.ReportDate, x.Currency })
            .IsUnique();
    }
}