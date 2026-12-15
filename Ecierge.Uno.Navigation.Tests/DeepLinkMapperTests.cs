namespace Ecierge.Uno.Navigation.Tests;

using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.Routing;

[TestClass, UnitTestCategory, NavigationTestCategory]
public class DeepLinkMapperTests
{
    private static readonly NavigationOptions Options = new() { DeepLinkScheme = "ecierge-console" };

    private static string? Map(string link, NavigationOptions? options = null)
     => DeepLinkMapper.ToRoutePath(new Uri(link, UriKind.RelativeOrAbsolute), options ?? Options);

    [TestMethod]
    public void A_link_of_the_custom_scheme_must_give_the_route_with_the_case_of_its_names()
    {
        Assert.AreEqual("Building/3f2a/Assets", Map("ecierge-console://Building/3f2a/Assets"), "Expected the first segment, which is read as a host, to keep its case.");
    }

    [TestMethod]
    public void The_scheme_of_a_link_must_be_compared_without_regard_to_case()
    {
        Assert.AreEqual("Building/3f2a", Map("ECIERGE-CONSOLE://Building/3f2a"), "Expected the scheme to match in any case.");
    }

    [TestMethod]
    public void A_query_and_a_fragment_must_not_be_part_of_the_route()
    {
        Assert.AreEqual("Building/3f2a/Assets", Map("ecierge-console://Building/3f2a/Assets?tab=2#top"), "Expected only the path to be the route.");
        Assert.AreEqual("Building/3f2a/Assets", Map("https://console.example.com/Building/3f2a/Assets?tab=2#top"), "Expected only the path of the address to be the route.");
    }

    [TestMethod]
    [DataRow("ecierge-console:Building/3f2a/Assets")]
    [DataRow("ecierge-console:/Building/3f2a/Assets")]
    [DataRow("ecierge-console:Building/3f2a/Assets?redirect=https://Login")]
    [DataRow("ecierge-console://Building/3f2a/Assets?redirect=https://Login")]
    [DataRow("ecierge-console:Building/3f2a/Assets#https://Login")]
    public void An_address_after_the_path_must_not_replace_the_route(string link)
    {
        Assert.AreEqual("Building/3f2a/Assets", Map(link), "Expected the route to be what follows the scheme, with or without slashes.");
    }

    [TestMethod]
    public void A_dialog_must_keep_its_qualifier_and_an_escaped_value_must_be_decoded()
    {
        Assert.AreEqual("Building/3f2a/Menu/!AddAsset", Map("ecierge-console://Building/3f2a/Menu/!AddAsset"), "Expected the dialog qualifier to be read.");
        Assert.AreEqual("Building/a b/Menu", Map("ecierge-console://Building/a%20b/Menu"), "Expected the escaped value to be read.");
    }

    [TestMethod]
    [DataRow("ecierge-console://Building/a%2Fb/Menu", "Building/a%2Fb/Menu")]
    [DataRow("ecierge-console://Building/50%25/Menu", "Building/50%25/Menu")]
    [DataRow("https://console.example.com/Building/why%3F/Menu", "Building/why%3F/Menu")]
    [DataRow("ecierge-console://Building/%21", "Building/%21")]
    [DataRow("ecierge-console://Building/!", "Building/%21")]
    [DataRow("ecierge-console://Building/%21private/Menu", "Building/%21private/Menu")]
    [DataRow("https://console.example.com/Building/%21private/Menu", "Building/%21private/Menu")]
    [DataRow("ecierge-console://Building/%21%21/Menu", "Building/%21!/Menu")]
    public void A_value_with_the_characters_of_the_route_syntax_must_stay_one_value(string link, string route)
    {
        Assert.AreEqual(route, Map(link), "Expected the value to be written as a route writes values.");
    }

    [TestMethod]
    [DataRow("ecierge-console://Building/*./Menu", "*.")]
    [DataRow("ecierge-console://Building/*../Menu", "*..")]
    [DataRow("https://console.example.com/Building/*./Menu", ".")]
    public void Only_an_address_of_the_web_must_have_the_mark_of_a_value_of_dots(string link, string value)
    {
        var route = Map(link);

        Assert.IsNotNull(route, "Expected the link to name a page.");
        Assert.AreEqual(value, RoutePath.UnescapeValue(route.Split('/')[1]), "Expected a link of the scheme to keep the value as it is written.");
    }

    [TestMethod]
    public void A_trailing_slash_must_not_change_the_route()
    {
        Assert.AreEqual("Building/3f2a", Map("ecierge-console://Building/3f2a/"), "Expected the trailing separator to be ignored.");
    }

    [TestMethod]
    public void A_link_of_another_scheme_must_not_be_a_route()
    {
        Assert.IsNull(Map("com.example.auth://callback/code"), "Expected the callback of a sign-in not to be taken for a page.");
        Assert.IsNull(Map("mailto:someone@example.com"), "Expected a link to a mailbox not to be a page.");
    }

    [TestMethod]
    public void A_custom_scheme_must_not_be_followed_unless_the_options_name_it()
    {
        Assert.IsNull(Map("ecierge-console://Building/3f2a", new NavigationOptions()), "Expected no custom scheme to be followed without a name.");
    }

    [TestMethod]
    public void A_link_of_the_web_must_give_its_path_as_the_route()
    {
        Assert.AreEqual("Building/3f2a/Details/Floors", Map("https://console.example.com/Building/3f2a/Details/Floors"), "Expected the path of the address to be the route.");
        Assert.AreEqual("Login", Map("http://localhost:5000/Login"), "Expected an address without the secure scheme to be a route too.");
    }

    [TestMethod]
    public void A_link_of_the_web_must_be_inside_the_base_path()
    {
        var options = new NavigationOptions { BasePath = "/console/" };

        Assert.AreEqual("Building/3f2a", Map("https://example.com/console/Building/3f2a", options), "Expected the base path to be removed.");
        Assert.IsNull(Map("https://example.com/other/Building/3f2a", options), "Expected a page of another application not to be taken.");
        Assert.IsNull(Map("https://example.com/consolex/Building/3f2a", options), "Expected a name that only starts like the base path not to match.");
        Assert.IsNull(Map("https://example.com/console", options), "Expected the base path itself to name no page.");
    }

    [TestMethod]
    [DataRow("/my app/", "https://example.com/my%20app/Building/3f2a")]
    [DataRow("/my%20app/", "https://example.com/my%20app/Building/3f2a")]
    [DataRow("/my app/", "https://example.com/my app/Building/3f2a")]
    [DataRow("/sites/my app", "https://example.com/sites/My%20App/Building/3f2a")]
    public void A_web_link_under_an_escaped_base_path_must_give_a_route(string basePath, string link)
    {
        Assert.AreEqual("Building/3f2a", Map(link, new NavigationOptions { BasePath = basePath }), "Expected the base path to be removed whether it is written with escapes or without them.");
    }

    [TestMethod]
    [DataRow("https://example.com/my%20app")]
    [DataRow("https://example.com/my%20app/")]
    [DataRow("https://example.com/my%20apps/Building/3f2a")]
    [DataRow("https://example.com/my/app/Building/3f2a")]
    public void A_web_link_outside_an_escaped_base_path_must_name_no_page(string link)
    {
        Assert.IsNull(Map(link, new NavigationOptions { BasePath = "/my app/" }), "Expected neither the base path itself nor a page beside it to be a page of the application.");
    }

    [TestMethod]
    public void A_link_without_a_path_must_name_no_page()
    {
        Assert.IsNull(Map("https://example.com/"), "Expected the root of the site to name no page.");
        Assert.IsNull(Map("https://example.com/index.html"), "Expected the page that the host serves for every address to name no page.");
        Assert.IsNull(Map("Building/3f2a"), "Expected a relative link to name no page.");
    }

    [TestMethod]
    [DataRow("ecierge-console://index.html")]
    [DataRow("ecierge-console:index.html")]
    public void A_link_of_the_custom_scheme_must_name_a_page_that_is_called_as_the_entry_page_of_a_web_host(string link)
    {
        Assert.AreEqual("index.html", Map(link), "Expected a link that no web host serves to keep the name of its page.");
    }

    [TestMethod]
    [DataRow("ecierge-console://-")]
    [DataRow("ecierge-console://-/Login")]
    [DataRow("ecierge-console://../Login")]
    [DataRow("ecierge-console://./Info")]
    public void A_link_must_not_carry_the_commands_of_the_text_of_a_route(string link)
    {
        Assert.IsNull(Map(link), "Expected a link not to go back, clear the history or start in another region.");
    }

    [TestMethod]
    [DataRow("ecierge-console://Building//Assets")]
    [DataRow("https://console.example.com/Building//Assets")]
    public void A_link_with_an_empty_segment_inside_must_name_no_page(string link)
    {
        Assert.IsNull(Map(link), "Expected a missing value not to be replaced by the segment after it.");
    }

    [TestMethod]
    [DataRow("ecierge-console:/%20")]
    [DataRow("ecierge-console:%20%09")]
    [DataRow("https://console.example.com/%20%09/")]
    [DataRow("https://console.example.com/%20/%20")]
    [DataRow("ecierge-console:%20/%09/%20")]
    public void A_link_whose_route_is_only_blanks_must_name_no_page(string link)
    {
        Assert.IsNull(Map(link), "Expected blanks not to be taken for a route.");
    }

    [TestMethod]
    [DataRow("ecierge-console://user:secret@Building/b1")]
    [DataRow("ecierge-console://user@Building/b1")]
    [DataRow("ecierge-console://:secret@Building/b1")]
    public void A_link_of_the_custom_scheme_with_a_user_in_it_must_name_no_page(string link)
    {
        Assert.IsNull(Map(link), "Expected the user and the password not to be read as a part of the name of the first segment.");
    }

    [TestMethod]
    public void An_at_sign_after_the_first_segment_must_stay_a_part_of_the_value()
    {
        Assert.AreEqual("Building/user@example.com", Map("ecierge-console://Building/user@example.com"), "Expected only what stands before a host to be taken for a user.");
    }

    [TestMethod]
    [DataRow("ecierge-console:Building/3f2a?code=secret#secret", "ecierge-console:Building/3f2a")]
    [DataRow("com.example.auth://user:secret@callback/signed?code=secret", "com.example.auth://callback/signed")]
    [DataRow("ftp://user:secret@example.com/a?code=secret", "ftp://example.com/a")]
    [DataRow("callback#id_token=secret", "callback")]
    public void A_link_without_its_secrets_must_still_tell_which_link_it_was(string link, string named)
    {
        Assert.AreEqual(named, new Uri(link, UriKind.RelativeOrAbsolute).WithoutSecrets(), "Expected the user, the query and the fragment to be left out.");
    }

    [TestMethod]
    public void A_missing_argument_must_be_refused()
    {
        Assert.ThrowsExactly<ArgumentNullException>(() => DeepLinkMapper.ToRoutePath(null!, Options), "Expected a missing link to be refused.");
        Assert.ThrowsExactly<ArgumentNullException>(() => DeepLinkMapper.ToRoutePath(new Uri("https://example.com/Login"), null!), "Expected missing options to be refused.");
    }
}
