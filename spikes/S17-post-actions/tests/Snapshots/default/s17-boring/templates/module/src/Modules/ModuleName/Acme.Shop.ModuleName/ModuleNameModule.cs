namespace Acme.Shop.ModuleName;

public static class ModuleNameModule
{
    public static string Describe()
    {
#if (withExample)
        return "ModuleName with example";
#else
        return "ModuleName";
#endif
    }
}
