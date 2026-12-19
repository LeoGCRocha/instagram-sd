using Instagram.Domain;

namespace Instagram.Application.Photos.Upload;

public enum CreatePendingStatus
{
    /// <summary>Both rows were inserted by this call.</summary>
    Created,

    /// <summary>The (owner, key) pair already existed; <see cref="CreatePendingResult.Photo"/> is the WINNER's photo.</summary>
    KeyAlreadyUsed,

    /// <summary>No such user; nothing was written.</summary>
    OwnerNotFound,
}

public sealed record CreatePendingResult(CreatePendingStatus Status, Photo? Photo);
