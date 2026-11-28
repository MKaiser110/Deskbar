namespace Deskbar.Core;

internal static class CalDavCollectionUri
{
    public static Uri Validate(Uri collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        if (!collection.IsAbsoluteUri || collection.Scheme != Uri.UriSchemeHttps ||
            collection.UserInfo.Length != 0 || collection.Query.Length != 0 || collection.Fragment.Length != 0)
        {
            throw new ArgumentException("The calendar collection must be an HTTPS URL without user info, query or fragment.", nameof(collection));
        }

        return collection;
    }
}
