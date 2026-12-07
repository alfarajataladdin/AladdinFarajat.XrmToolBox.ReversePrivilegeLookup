using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.IO;
using System.Linq;
using System.Reflection;
using XrmToolBox.Extensibility;
using XrmToolBox.Extensibility.Interfaces;

namespace AladdinFarajat.XrmToolBox.ReversePrivilegeLookup
{
    // Do not forget to update version number and author (company attribute) in AssemblyInfo.cs class
    // To generate Base64 string for Images below, you can use https://www.base64-image.de/
    [Export(typeof(IXrmToolBoxPlugin)),
        ExportMetadata("Name", "Reverse Privilege Lookup"),
        ExportMetadata("Description", "Find which Security Roles and Users hold any table or miscellaneous privilege (e.g., Export to Excel, Bulk Delete, Record Delete) along with access depth."),
        // Please specify the base64 content of a 32x32 pixels image
        ExportMetadata("SmallImageBase64", SmallImageBase64),
     ExportMetadata("BigImageBase64", BigImageBase64),
     ExportMetadata("BackgroundColor", "White"),
     ExportMetadata("PrimaryFontColor", "#1E3A8A"),
     ExportMetadata("SecondaryFontColor", "Gray")]
   
    public class MyPlugin : PluginBase
    {

        // Paste the two lines from PluginIcons.txt here:
        private const string SmallImageBase64 = "iVBORw0KGgoAAAANSUhEUgAAACAAAAAgCAYAAABzenr0AAAAAXNSR0IArs4c6QAAAARnQU1BAACxjwv8YQUAAAAJcEhZcwAADsMAAA7DAcdvqGQAAAM2SURBVFhH7VZdSFNhGN6NS2cXUjchRAVdiF1UFFQUXUoXFf5AzcjQMCkK7Qc3Swgx+3Gbc/6UxPxLjYToQiiztTmnDi+ilhToLI38xzm3OX+2c7a98Z51xvzOpptaEfjAA9/e7/3e5znf++18h8fbwCpRrqcTkWT8j6FUCzHl3a50yXvqjaKLpm812a1IHGMM5zCHXLcmlOshrqzLdb1YTRvkOtpxRWm1J4hHYVeyEbaf7meIY4zhHOZgLq4p7YGdZL2QgKLyDvqJTEONPWhz2NIrzI6jV3/6BFci5uKaYpXTjjVKO2lpWGYUXS4qsXAS9mYMcYqHS6xxXj4NJe30MKkTFBV6N6fQWrgnbRBK2ikTqRMUGwY2DPy3BnYn9ULKxedQLLoJ5zJrIT7lw+oMlHRQtrjU7xyB5Yii87XRHLbcPwmHMj6HZ0CioYcOZob2EsKn1ssOLxGdfXVkye/RpzuguvVTH6kTFBK1s+d4zjBHLBCr8i8xInP1W8HUI4VR0zyMmN0MpwwNMNcYy8yPNBywQB0vktQKCLmOLhJKp2hSjGRCWovvKVGMFfbn+JCBMcfkVUddJrUCAi8jvIRIQZL5N+56t7w5niPsT2t71m+jghekVlDglbrSDfjyXjJTeEadxRFlOWZxw3TvMzdjoEYQ+jmo7HbuK3ztsJKi/mwqEDIGLG/PcoRZTs56PLaPikWvgWgDqbMsJCqqJqlwcoEUZpl9Teo9gI2xSw4fywmb2zM951mwt56imbza6CpSY1nUaSHyoYr6EqwV+8/oYUa5xdsGXS5n66fsHpfla7N3+9GAUnCC1FgR+I2HJhLyRijSADI3u8j3T7CoLsDEgA7GzfNgGuxw2/S3KXbOpIiCPnFEOlk/JDA78c7ZFqwd7FkIRstjAQzc2QRGMX/1JhB4JrLrbQFf05k5DfCt/hjTax9rBH12ZVRBv5hvQHGWazJRoXcJZRrKnCo1LeLXMBLHUjU1UdZJMz2erdsc57/mRw4vZl1NYEtkGvqRRO20IXGMMTLPH4FMGEURQjIvLFRqYRuSjAcDx4QoIvQX03oBTRhFfC0a6Bfz88j5vwY0Qsb+GX4B+p44nyUHbhgAAAAASUVORK5CYII=";
        private const string BigImageBase64 = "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";

        public override IXrmToolBoxPluginControl GetControl()
        {
            return new MyPluginControl();
        }

        /// <summary>
        /// Constructor 
        /// </summary>
        public MyPlugin()
        {
            // If you have external assemblies that you need to load, uncomment the following to 
            // hook into the event that will fire when an Assembly fails to resolve
            // AppDomain.CurrentDomain.AssemblyResolve += new ResolveEventHandler(AssemblyResolveEventHandler);
        }

        /// <summary>
        /// Event fired by CLR when an assembly reference fails to load
        /// Assumes that related assemblies will be loaded from a subfolder named the same as the Plugin
        /// For example, a folder named Sample.XrmToolBox.MyPlugin 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="args"></param>
        /// <returns></returns>
        private Assembly AssemblyResolveEventHandler(object sender, ResolveEventArgs args)
        {
            Assembly loadAssembly = null;
            Assembly currAssembly = Assembly.GetExecutingAssembly();

            // base name of the assembly that failed to resolve
            var argName = args.Name.Substring(0, args.Name.IndexOf(","));

            // check to see if the failing assembly is one that we reference.
            List<AssemblyName> refAssemblies = currAssembly.GetReferencedAssemblies().ToList();
            var refAssembly = refAssemblies.Where(a => a.Name == argName).FirstOrDefault();

            // if the current unresolved assembly is referenced by our plugin, attempt to load
            if (refAssembly != null)
            {
                // load from the path to this plugin assembly, not host executable
                string dir = Path.GetDirectoryName(currAssembly.Location).ToLower();
                string folder = Path.GetFileNameWithoutExtension(currAssembly.Location);
                dir = Path.Combine(dir, folder);

                var assmbPath = Path.Combine(dir, $"{argName}.dll");

                if (File.Exists(assmbPath))
                {
                    loadAssembly = Assembly.LoadFrom(assmbPath);
                }
                else
                {
                    throw new FileNotFoundException($"Unable to locate dependency: {assmbPath}");
                }
            }

            return loadAssembly;
        }
    }
}