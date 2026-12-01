namespace CodeWalker.Core.Properties
{
    // Unity ships CodeWalker's original binary resource in StreamingAssets.
    internal static class Resources
    {
        internal static byte[] magic => PathUtil.ReadAllBytes("magic.dat");
    }
}
