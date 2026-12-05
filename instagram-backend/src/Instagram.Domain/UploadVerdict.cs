namespace Instagram.Domain;

public enum UploadVerdictKind
{
    /// <summary>The photo is Pending and the object matches: it should become Uploaded.</summary>
    Confirm,

    /// <summary>The photo is already Uploaded: a replay, nothing to change.</summary>
    AlreadyConfirmed,

    /// <summary>The photo is Pending but the object does not match: it should become Error.</summary>
    Reject,

    /// <summary>The photo already failed: nothing to change.</summary>
    AlreadyRejected,
}

/// <param name="Kind">What should happen to the photo.</param>
/// <param name="Reason">Why it is rejected; set only for <see cref="UploadVerdictKind.Reject"/>.</param>
public readonly record struct UploadVerdict(UploadVerdictKind Kind, string? Reason = null);
