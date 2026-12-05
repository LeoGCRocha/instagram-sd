namespace Instagram.Application.Photos;

public enum ConfirmUploadOutcome
{
    /// <summary>This call moved the photo from Pending to Uploaded.</summary>
    Confirmed,

    /// <summary>
    /// The photo was already Uploaded (a redelivered event, or a retry after a crash). Downstream work
    /// such as publishing PhotoUploaded must still happen: the earlier attempt may have died before it.
    /// </summary>
    AlreadyConfirmed,

    /// <summary>The uploaded object does not match the request (or the photo already failed); nothing downstream.</summary>
    Rejected,

    /// <summary>No photo owns this object key.</summary>
    PhotoNotFound,
}
