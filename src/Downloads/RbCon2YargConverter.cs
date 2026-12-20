using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace YargSongBrowser.Downloads
{
    /// <summary>
    /// The <see cref="IConConverter"/> backed by the colocated RbCon2Yarg
    /// library: <c>RbCon2Yarg.dll</c> (an external library, not part of this
    /// project and not provided) dropped next to
    /// this plugin's DLL by hand - see docs/INSTALL.md. The library is loaded
    /// reflectively, so the plugin builds and runs without it; when the DLL is
    /// absent or unreadable the feature simply switches off and CONs are
    /// stored as they are.
    /// </summary>
    public sealed class RbCon2YargConverter : IConConverter
    {
        /// <summary>The file looked for next to the plugin's own assembly.</summary>
        public const string LibraryFileName = "RbCon2Yarg.dll";

        private readonly MethodInfo _convertFile;
        private readonly FieldInfo _versionField;

        private RbCon2YargConverter(MethodInfo convertFile, FieldInfo versionField)
        {
            _convertFile = convertFile;
            _versionField = versionField;
        }

        public bool Available => _convertFile != null;

        /// <summary>The library's version string, or null when unavailable.</summary>
        public string Version
        {
            get
            {
                try { return _versionField?.GetValue(null) as string; }
                catch { return null; }
            }
        }

        /// <summary>
        /// Looks for <see cref="LibraryFileName"/> next to the plugin's own
        /// assembly and, when it is there, binds to
        /// <c>RbCon2Yarg.Converter.ConvertFile</c>. Returns null when the
        /// library is absent or does not have the expected shape;
        /// <paramref name="log"/> (optional) receives one line explaining the
        /// outcome. Never throws.
        /// </summary>
        public static RbCon2YargConverter TryLoad(Action<string> log = null)
        {
            string dll;
            try
            {
                string dir = Path.GetDirectoryName(typeof(RbCon2YargConverter).Assembly.Location);
                dll = Path.Combine(dir ?? ".", LibraryFileName);
                if (!File.Exists(dll))
                {
                    log?.Invoke(LibraryFileName + " is not next to the plugin; Rock Band CON downloads will be stored as they are.");
                    return null;
                }

                Assembly assembly = Assembly.LoadFrom(dll);
                Type converter = assembly.GetType("RbCon2Yarg.Converter");
                if (converter == null)
                {
                    log?.Invoke(LibraryFileName + " does not contain RbCon2Yarg.Converter; external processing is off.");
                    return null;
                }

                MethodInfo convertFile = converter.GetMethod("ConvertFile", new[] { typeof(string), typeof(string) });
                if (convertFile == null)
                {
                    log?.Invoke(LibraryFileName + " has no Converter.ConvertFile(string, string); external processing is off.");
                    return null;
                }

                var instance = new RbCon2YargConverter(convertFile, converter.GetField("Version"));
                log?.Invoke("External processing active: " + LibraryFileName + " v" + (instance.Version ?? "?") +
                            " - Rock Band CONs will be processed on download.");
                return instance;
            }
            catch (Exception e) when (e is IOException || e is BadImageFormatException ||
                                      e is ReflectionTypeLoadException || e is FileLoadException ||
                                      e is UnauthorizedAccessException)
            {
                log?.Invoke("Could not load " + LibraryFileName + "; external processing is off. " + e.Message);
                return null;
            }
        }

        /// <summary>
        /// Converts the CON into <paramref name="destination"/> through the
        /// library's <c>Converter.ConvertFile(conPath, outDir)</c>. A hard
        /// library failure becomes a <see cref="ConConversionException"/>; the
        /// report is read reflectively (its fields are public).
        /// </summary>
        public ConConversion Convert(string conPath, string destination)
        {
            object report;
            try
            {
                report = _convertFile.Invoke(null, new object[] { conPath, destination });
            }
            catch (TargetInvocationException e) when (e.InnerException != null)
            {
                throw new ConConversionException(Describe(e.InnerException), e.InnerException);
            }

            if (report == null)
                throw new ConConversionException("The conversion library returned no report.");

            var result = new ConConversion();
            Type reportType = report.GetType();

            object songsValue = ReadField(reportType, report, "Songs");
            if (songsValue is IEnumerable songs)
            {
                foreach (object song in songs)
                {
                    result.SongCount++;
                    if (IsTrue(ReadField(song.GetType(), song, "AudioDecrypted")))
                        result.AnyProcessed = true;
                }
            }

            object warnings = ReadField(reportType, report, "Warnings");
            if (warnings is IEnumerable list)
                foreach (object w in list)
                    result.Warnings.Add(System.Convert.ToString(w));

            return result;
        }

        private static object ReadField(Type type, object instance, string name)
        {
            FieldInfo field = type.GetField(name);
            return field == null ? null : field.GetValue(instance);
        }

        private static bool IsTrue(object value) => value is true;

        private static string Describe(Exception e)
        {
            // The library raises ConverterException for hard failures; surface
            // its message to the player.
            return e.Message;
        }
    }
}
