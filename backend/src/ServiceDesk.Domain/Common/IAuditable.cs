namespace ServiceDesk.Domain.Common;

/// <summary>
/// Marks a mutable business record that carries creation/update metadata and optimistic concurrency.
/// </summary>
public interface IAuditable
{
    DateTime CreatedAtUtc { get; set; }

    Guid? CreatedBy { get; set; }

    DateTime? UpdatedAtUtc { get; set; }

    Guid? UpdatedBy { get; set; }

    byte[] RowVersion { get; set; }
}
