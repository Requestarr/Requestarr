namespace Requestarr.Core.Discord.Help
{
    public enum HelpTree
    {
        User,
        Admin,

        // Members' help as an admin opens it from their own ("What members see"): with everything.
        AdminUser
    }

    // Which help a button or menu belongs to, as its ID says it.
    public static class HelpTrees
    {
        public static string Key(HelpTree tree) => tree switch
        {
            HelpTree.Admin => "admin",
            HelpTree.AdminUser => "adminuser",
            _ => "user"
        };

        public static HelpTree Parse(string key) => key switch
        {
            "admin" => HelpTree.Admin,
            "adminuser" => HelpTree.AdminUser,
            _ => HelpTree.User
        };
    }
}
