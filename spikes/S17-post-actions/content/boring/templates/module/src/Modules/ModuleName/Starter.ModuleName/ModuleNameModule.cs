namespace Starter.ModuleName;

public static class ModuleNameModule
{
    public static string Describe()
    {
//-:cnd:noEmit
#if (withExample)
        return "ModuleName with example";
#else
        return "ModuleName";
#endif
//+:cnd:noEmit
    }
}
