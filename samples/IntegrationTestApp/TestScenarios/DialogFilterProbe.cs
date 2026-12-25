// Copyright (c) Mythetech. Licensed under the MIT License.
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Hermes;
using Hermes.Abstractions;

namespace IntegrationTestApp.TestScenarios;

/// <summary>Asks the GTK Open dialog which files its filters show, then cancels it.</summary>
public static unsafe partial class DialogFilterProbe
{
    private const int DisplayName = 1 << 2;
    private const int Cancel = -6;
    private const string Gtk = "libgtk-3.so.0", GObject = "libgobject-2.0.so.0", GLib = "libglib-2.0.so.0";

    private static readonly List<string> Shown = [];

    /// <summary>Null when each filter has its own entry and shows only files with its extensions.</summary>
    public static Task<string?> RunAsync(HermesWindow window)
    {
        window.Invoke(() =>
        {
            g_timeout_add(500, &InspectOpenDialog, 0);
            window.Dialogs.ShowOpenFile("Filter probe", null, false,
            [
                new DialogFilter("Solutions", ["sln", ".slnx"]),
                new DialogFilter("Images", ["*.png"]),
            ]);
        });

        var shown = string.Join(", ", Shown);
        const string expected = "Solutions:App.sln, Solutions:App.slnx, Images:LOGO.PNG";
        return Task.FromResult(shown == expected ? null : $"the filters show '{shown}', expected '{expected}'");
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int InspectOpenDialog(nint data)
    {
        var windows = gtk_window_list_toplevels();
        for (var node = (GList*)windows; node != null; node = node->Next)
        {
            if (!g_type_check_instance_is_a(node->Data, gtk_file_chooser_get_type()))
                continue;

            var filters = gtk_file_chooser_list_filters(node->Data);
            for (var filter = (GList*)filters; filter != null; filter = filter->Next)
            {
                var name = Marshal.PtrToStringUTF8(gtk_file_filter_get_name(filter->Data));
                foreach (var file in new[] { "App.sln", "App.slnx", "LOGO.PNG", "notes.txt" })
                {
                    if (Shows(filter->Data, file))
                        Shown.Add($"{name}:{file}");
                }
            }
            g_slist_free(filters);
            gtk_dialog_response(node->Data, Cancel);
        }
        g_list_free(windows);
        return 0;
    }

    private static bool Shows(nint filter, string file)
    {
        var name = Marshal.StringToCoTaskMemUTF8(file);
        var info = new GtkFileFilterInfo { Contains = DisplayName, DisplayName = name };
        var shows = gtk_file_filter_filter(filter, &info);
        Marshal.FreeCoTaskMem(name);
        return shows;
    }

    // GSList starts with the same two fields.
    [StructLayout(LayoutKind.Sequential)]
    private struct GList
    {
        public nint Data;
        public GList* Next;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GtkFileFilterInfo
    {
        public int Contains;
        public nint FileName;
        public nint Uri;
        public nint DisplayName;
        public nint MimeType;
    }

    [LibraryImport(GLib)]
    private static partial uint g_timeout_add(uint interval, delegate* unmanaged[Cdecl]<nint, int> function, nint data);

    [LibraryImport(GLib)]
    private static partial void g_list_free(nint list);

    [LibraryImport(GLib)]
    private static partial void g_slist_free(nint list);

    [LibraryImport(GObject)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool g_type_check_instance_is_a(nint instance, nuint type);

    [LibraryImport(Gtk)]
    private static partial nint gtk_window_list_toplevels();

    [LibraryImport(Gtk)]
    private static partial nuint gtk_file_chooser_get_type();

    [LibraryImport(Gtk)]
    private static partial nint gtk_file_chooser_list_filters(nint chooser);

    [LibraryImport(Gtk)]
    private static partial nint gtk_file_filter_get_name(nint filter);

    [LibraryImport(Gtk)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool gtk_file_filter_filter(nint filter, GtkFileFilterInfo* info);

    [LibraryImport(Gtk)]
    private static partial void gtk_dialog_response(nint dialog, int response);
}
