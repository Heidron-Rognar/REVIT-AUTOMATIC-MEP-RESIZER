using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace MepResizer.Core.Tests
{
    /// <summary>Marks a parameterless public method as a test.</summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
    public sealed class TestAttribute : Attribute
    {
    }

    public sealed class AssertionException : Exception
    {
        public AssertionException(string message) : base(message)
        {
        }
    }

    public static class Assert
    {
        public static void True(bool condition, string message = null)
        {
            if (!condition) throw new AssertionException(message ?? "Expected the condition to be true.");
        }

        public static void False(bool condition, string message = null)
        {
            if (condition) throw new AssertionException(message ?? "Expected the condition to be false.");
        }

        public static void Equal(double expected, double actual, double tolerance = 1e-9, string message = null)
        {
            double scale = Math.Max(1.0, Math.Abs(expected));
            if (double.IsNaN(actual) || Math.Abs(expected - actual) > tolerance * scale)
            {
                throw new AssertionException(Describe(message) + string.Format(CultureInfo.InvariantCulture,
                    "Expected {0:R}, got {1:R} (tolerance {2:R}).", expected, actual, tolerance));
            }
        }

        public static void Equal(int expected, int actual, string message = null)
        {
            if (expected != actual)
                throw new AssertionException(Describe(message) + string.Format(CultureInfo.InvariantCulture,
                    "Expected {0}, got {1}.", expected, actual));
        }

        public static void Equal(string expected, string actual, string message = null)
        {
            if (!string.Equals(expected, actual, StringComparison.Ordinal))
                throw new AssertionException(Describe(message) + string.Format(CultureInfo.InvariantCulture,
                    "Expected \"{0}\", got \"{1}\".", expected, actual));
        }

        /// <summary>Exact equality for enums, booleans and other value types.</summary>
        public static void Same<T>(T expected, T actual, string message = null)
        {
            if (!object.Equals(expected, actual))
                throw new AssertionException(Describe(message) + string.Format(CultureInfo.InvariantCulture,
                    "Expected {0}, got {1}.", expected, actual));
        }

        public static void NotNull(object value, string message = null)
        {
            if (value == null) throw new AssertionException(Describe(message) + "Expected a value, got null.");
        }

        public static void Null(object value, string message = null)
        {
            if (value != null) throw new AssertionException(Describe(message) + "Expected null, got a value.");
        }

        public static void Contains(string haystack, string needle, string message = null)
        {
            if (haystack == null || haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) < 0)
                throw new AssertionException(Describe(message) + string.Format(CultureInfo.InvariantCulture,
                    "Expected \"{0}\" to contain \"{1}\".", haystack, needle));
        }

        public static void Throws<TException>(Action action, string message = null) where TException : Exception
        {
            try
            {
                action();
            }
            catch (TException)
            {
                return;
            }

            throw new AssertionException(Describe(message) + "Expected a " + typeof(TException).Name + ".");
        }

        private static string Describe(string message)
        {
            return string.IsNullOrEmpty(message) ? string.Empty : message + " ";
        }
    }

    public static class TestRunner
    {
        public static int Run(Assembly assembly)
        {
            int passed = 0;
            var failures = new List<string>();

            foreach (Type type in assembly.GetTypes().OrderBy(t => t.FullName, StringComparer.Ordinal))
            {
                if (type.IsAbstract || type.IsGenericTypeDefinition) continue;

                List<MethodInfo> methods = type
                    .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                    .Where(m => m.GetCustomAttributes(typeof(TestAttribute), false).Length > 0)
                    .OrderBy(m => m.Name, StringComparer.Ordinal)
                    .ToList();

                if (methods.Count == 0) continue;

                object instance = Activator.CreateInstance(type);
                Console.WriteLine(type.Name);

                foreach (MethodInfo method in methods)
                {
                    string name = type.Name + "." + method.Name;
                    try
                    {
                        method.Invoke(instance, null);
                        passed++;
                        Console.WriteLine("  pass  " + method.Name);
                    }
                    catch (TargetInvocationException ex)
                    {
                        Exception inner = ex.InnerException ?? ex;
                        failures.Add(name + ": " + inner.Message);
                        Console.WriteLine("  FAIL  " + method.Name + " - " + inner.Message);
                    }
                }
            }

            Console.WriteLine();
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "{0} passed, {1} failed", passed, failures.Count));

            if (failures.Count > 0)
            {
                Console.WriteLine();
                Console.WriteLine("Failures:");
                foreach (string failure in failures) Console.WriteLine("  " + failure);
            }

            return failures.Count == 0 ? 0 : 1;
        }
    }
}
