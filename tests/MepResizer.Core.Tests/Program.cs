using System.Reflection;

namespace MepResizer.Core.Tests
{
    public static class Program
    {
        public static int Main(string[] args)
        {
            return TestRunner.Run(typeof(Program).GetTypeInfo().Assembly);
        }
    }
}
