using System.Text;

namespace SaaSPlatform.Core.Tenants;

/// <summary>Turns an organisation name into a slug: "Acme Ltd." becomes "acme-ltd".</summary>
public static class SlugGenerator
{
    public static string FromName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        var slug = new StringBuilder(name.Length);
        var lastWasDash = true; // avoids a dash at the start

        foreach (var c in name.ToLowerInvariant())
        {
            if (c is (>= 'a' and <= 'z') or (>= '0' and <= '9'))
            {
                slug.Append(c);
                lastWasDash = false;
            }
            else if (!lastWasDash)
            {
                // Spaces, dots and anything else become a single dash.
                slug.Append('-');
                lastWasDash = true;
            }
        }

        return slug.ToString().TrimEnd('-');
    }
}
