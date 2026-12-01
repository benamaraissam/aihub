using McpStore.Domain.Enums;

namespace McpStore.Application.Access;

/// <summary>Moderation status rules: only public entries go through the review queue.</summary>
public static class Publication
{
    public static PublicationStatus InitialStatus(Visibility visibility, bool isAdmin, bool requireModeration) =>
        visibility == Visibility.Private || isAdmin || !requireModeration ? PublicationStatus.Approved : PublicationStatus.Pending;

    /// <summary>Going private skips moderation; going public sends the entry back to review (unless an admin does it).</summary>
    public static PublicationStatus StatusAfterVisibilityChange(PublicationStatus current, Visibility visibility, bool isAdmin, bool requireModeration) =>
        current == PublicationStatus.Archived
            ? current
            : visibility == Visibility.Private
                ? PublicationStatus.Approved
                : InitialStatus(Visibility.Public, isAdmin, requireModeration);
}
