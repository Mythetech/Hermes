// Copyright (c) Mythetech. Licensed under the MIT License.
#include "HermesWindow.h"
#include "Exports.h"
#include <string.h>
#include <stdio.h>
#include <stdlib.h>
#include <pthread.h>
#include <libsoup/soup.h>

#ifdef GDK_WINDOWING_WAYLAND
#include <gdk/gdkwayland.h>
#endif

#ifdef GDK_WINDOWING_X11
#include <gdk/gdkx.h>
#include <X11/Xatom.h>
#endif

#define HERMES_RESIZE_BORDER 6

// Thread ID for the UI thread
static pthread_t g_uiThreadId = 0;
static gboolean g_gtkInitialized = FALSE;
static bool g_accessoryMode = false;

// The window whose WaitForClose is running gtk_main. Kept outside HermesWindow so WaitForClose never
// touches hw after gtk_main returns: the window may have been disposed from inside the loop.
static HermesWindow* g_loopWindow = NULL;

// ============================================================================
// Application Lifecycle
// ============================================================================

void Hermes_App_SetAccessoryMode(void) {
    g_accessoryMode = true;
}

void Hermes_App_Init(int* argc, char*** argv) {
    if (g_gtkInitialized) return;

    gtk_init(argc, argv);
    g_uiThreadId = pthread_self();
    g_gtkInitialized = TRUE;
}

gboolean hermes_gtk_ready(void) {
    return g_gtkInitialized;
}

gboolean hermes_is_ui_thread(void) {
    return g_gtkInitialized && pthread_equal(pthread_self(), g_uiThreadId);
}

void Hermes_App_Run(void) {
    gtk_main();
}

void Hermes_App_Quit(void) {
    gtk_main_quit();
}

void Hermes_App_ActivateProcessWindow(int pid) {
#ifdef GDK_WINDOWING_X11
    GdkDisplay* gdkDisplay = gdk_display_get_default();
    if (!gdkDisplay || !GDK_IS_X11_DISPLAY(gdkDisplay)) return;

    Display* display = gdk_x11_display_get_xdisplay(gdkDisplay);
    Window root = gdk_x11_get_default_root_xwindow();

    Atom clientListAtom = XInternAtom(display, "_NET_CLIENT_LIST", False);
    Atom pidAtom = XInternAtom(display, "_NET_WM_PID", False);
    Atom activeAtom = XInternAtom(display, "_NET_ACTIVE_WINDOW", False);

    Atom actualType;
    int actualFormat;
    unsigned long numItems, bytesAfter;
    unsigned char* data = NULL;

    if (XGetWindowProperty(display, root, clientListAtom, 0, ~0L, False,
                           XA_WINDOW, &actualType, &actualFormat,
                           &numItems, &bytesAfter, &data) != Success || !data) {
        return;
    }

    Window* windows = (Window*)data;
    for (unsigned long i = 0; i < numItems; i++) {
        unsigned char* pidData = NULL;
        Atom pidType;
        int pidFormat;
        unsigned long pidItems, pidBytesAfter;

        if (XGetWindowProperty(display, windows[i], pidAtom, 0, 1, False,
                               XA_CARDINAL, &pidType, &pidFormat,
                               &pidItems, &pidBytesAfter, &pidData) == Success && pidData) {
            unsigned long windowPid = *(unsigned long*)pidData;
            XFree(pidData);

            if ((int)windowPid == pid) {
                XEvent event = {0};
                event.xclient.type = ClientMessage;
                event.xclient.window = windows[i];
                event.xclient.message_type = activeAtom;
                event.xclient.format = 32;
                event.xclient.data.l[0] = 2;
                event.xclient.data.l[1] = CurrentTime;
                event.xclient.data.l[2] = 0;

                XSendEvent(display, root, False,
                           SubstructureNotifyMask | SubstructureRedirectMask, &event);
                XFlush(display);
                break;
            }
        }
    }

    XFree(data);
#else
    (void)pid;
#endif
}

// ============================================================================
// Internal Event Handlers
// ============================================================================

// Every path that tears the window down (Close's idle, GTK's default delete-event handler,
// hermes_window_destroy) emits "destroy", so forgetting the pointers here is what stops a later
// hermes_window_destroy from destroying the freed window a second time, and the exports from touching
// the freed WebView. That use-after-free printed a Gtk-CRITICAL on most closes and segfaulted on others
// (seen on arm64 CI after a passed smoke run).
//
// Quitting here rather than in Close is what ends WaitForClose when the user closes the window from the
// title bar: GTK's default delete-event handler destroys the window without going through Close.
static void on_window_destroyed(GtkWidget* widget, gpointer user_data) {
    HermesWindow* hw = (HermesWindow*)user_data;
    hw->window = NULL;
    hw->container = NULL;
    hw->webView = NULL;

    if (hw == g_loopWindow && gtk_main_level() > 0) {
        gtk_main_quit();
    }
}

// Emits the delete-event the window manager's close button sends, so onClosing is asked here too.
// gtk_window_close would do nothing while a native dialog holds the grab, or before the window is shown.
static gboolean close_widget_idle(gpointer data) {
    gboolean refused = FALSE;
    g_signal_emit_by_name(data, "delete-event", NULL, &refused);
    if (!refused) {
        gtk_widget_destroy(GTK_WIDGET(data));
    }
    return G_SOURCE_REMOVE;
}

static gboolean on_window_delete(GtkWidget* widget, GdkEvent* event, gpointer user_data) {
    HermesWindow* hw = (HermesWindow*)user_data;
    if (hw->onClosing) {
        bool shouldClose = hw->onClosing();
        return shouldClose ? FALSE : TRUE;
    }
    return FALSE;
}

static gboolean on_window_configure(GtkWidget* widget, GdkEventConfigure* event, gpointer user_data) {
    HermesWindow* hw = (HermesWindow*)user_data;

    // Fire Resized only when size actually changed
    if (event->width != hw->lastWidth || event->height != hw->lastHeight) {
        hw->lastWidth = event->width;
        hw->lastHeight = event->height;
        if (hw->onResized) {
            hw->onResized(event->width, event->height);
        }
    }

    // Fire Moved only when position actually changed
    if (event->x != hw->lastX || event->y != hw->lastY) {
        hw->lastX = event->x;
        hw->lastY = event->y;
        if (hw->onMoved) {
            hw->onMoved(event->x, event->y);
        }
    }

    return FALSE;
}

static gboolean on_window_focus_in(GtkWidget* widget, GdkEventFocus* event, gpointer user_data) {
    HermesWindow* hw = (HermesWindow*)user_data;
    if (hw->onFocusIn) {
        hw->onFocusIn();
    }
    return FALSE;
}

static gboolean on_window_focus_out(GtkWidget* widget, GdkEventFocus* event, gpointer user_data) {
    HermesWindow* hw = (HermesWindow*)user_data;
    if (hw->onFocusOut) {
        hw->onFocusOut();
    }
    return FALSE;
}

// ============================================================================
// Edge Resize Handling (for undecorated / Wayland windows)
// ============================================================================

static int get_resize_edge(int x, int y, int w, int h, int border) {
    gboolean top = y < border, bottom = y > h - border;
    gboolean left = x < border, right = x > w - border;

    if (top && left)     return GDK_WINDOW_EDGE_NORTH_WEST;
    if (top && right)    return GDK_WINDOW_EDGE_NORTH_EAST;
    if (bottom && left)  return GDK_WINDOW_EDGE_SOUTH_WEST;
    if (bottom && right) return GDK_WINDOW_EDGE_SOUTH_EAST;
    if (top)    return GDK_WINDOW_EDGE_NORTH;
    if (bottom) return GDK_WINDOW_EDGE_SOUTH;
    if (left)   return GDK_WINDOW_EDGE_WEST;
    if (right)  return GDK_WINDOW_EDGE_EAST;
    return -1;
}

static gboolean on_edge_motion(GtkWidget* widget, GdkEventMotion* event, gpointer data) {
    HermesWindow* hw = (HermesWindow*)data;
    if (gtk_window_is_maximized(GTK_WINDOW(hw->window))) return FALSE;
    if (!gtk_window_get_resizable(GTK_WINDOW(hw->window))) return FALSE;

    int w = gtk_widget_get_allocated_width(widget);
    int h = gtk_widget_get_allocated_height(widget);
    int edge = get_resize_edge((int)event->x, (int)event->y, w, h, HERMES_RESIZE_BORDER);

    const char* cursor_name = NULL;
    switch (edge) {
        case GDK_WINDOW_EDGE_NORTH:      cursor_name = "n-resize"; break;
        case GDK_WINDOW_EDGE_SOUTH:      cursor_name = "s-resize"; break;
        case GDK_WINDOW_EDGE_WEST:       cursor_name = "w-resize"; break;
        case GDK_WINDOW_EDGE_EAST:       cursor_name = "e-resize"; break;
        case GDK_WINDOW_EDGE_NORTH_WEST: cursor_name = "nw-resize"; break;
        case GDK_WINDOW_EDGE_NORTH_EAST: cursor_name = "ne-resize"; break;
        case GDK_WINDOW_EDGE_SOUTH_WEST: cursor_name = "sw-resize"; break;
        case GDK_WINDOW_EDGE_SOUTH_EAST: cursor_name = "se-resize"; break;
    }

    GdkWindow* gdk_win = gtk_widget_get_window(widget);
    if (cursor_name) {
        GdkCursor* cursor = gdk_cursor_new_from_name(
            gdk_window_get_display(gdk_win), cursor_name);
        gdk_window_set_cursor(gdk_win, cursor);
        if (cursor) g_object_unref(cursor);
    } else {
        gdk_window_set_cursor(gdk_win, NULL);
    }
    return FALSE;
}

static gboolean on_edge_button_press(GtkWidget* widget, GdkEventButton* event, gpointer data) {
    HermesWindow* hw = (HermesWindow*)data;
    if (event->button != 1) return FALSE;
    if (gtk_window_is_maximized(GTK_WINDOW(hw->window))) return FALSE;
    if (!gtk_window_get_resizable(GTK_WINDOW(hw->window))) return FALSE;

    int w = gtk_widget_get_allocated_width(widget);
    int h = gtk_widget_get_allocated_height(widget);
    int edge = get_resize_edge((int)event->x, (int)event->y, w, h, HERMES_RESIZE_BORDER);

    if (edge >= 0) {
        // Use event->time, not GDK_CURRENT_TIME — Wayland compositors
        // validate the serial and reject stale timestamps
        gtk_window_begin_resize_drag(GTK_WINDOW(hw->window),
            (GdkWindowEdge)edge, event->button,
            (int)event->x_root, (int)event->y_root, event->time);
        return TRUE;
    }
    return FALSE;
}

// Capture button timestamps for Wayland drag/resize compatibility
static gboolean on_button_press_timestamp(GtkWidget* widget, GdkEventButton* event, gpointer data) {
    HermesWindow* hw = (HermesWindow*)data;
    hw->lastButtonTime = event->time;
    return FALSE;  // Don't consume — let other handlers process
}

// Shrink the WebView's input region so pointer events near the window edges
// pass through to the parent GtkWindow surface. The WebView still renders
// edge-to-edge (no visible border), but the outer strip becomes a "dead zone"
// for input, allowing GTK CSD resize grips or our custom edge handlers to work.
static void on_webview_size_allocate(GtkWidget* widget, GdkRectangle* allocation, gpointer data) {
    int border = HERMES_RESIZE_BORDER;

    // Don't inset if the allocation is too small
    if (allocation->width <= 2 * border || allocation->height <= 2 * border)
        return;

    cairo_rectangle_int_t rect = {
        border, border,
        allocation->width - 2 * border,
        allocation->height - 2 * border
    };
    cairo_region_t* region = cairo_region_create_rectangle(&rect);
    gtk_widget_input_shape_combine_region(widget, region);
    cairo_region_destroy(region);
}

// ============================================================================
// Custom Titlebar Drag Handling
// ============================================================================

static void handle_drag_message(HermesWindow* hw, const char* message) {
    // Parse action from JSON: {"type":"hermes-drag","action":"..."}
    const char* actionKey = "\"action\":\"";
    const char* actionStart = strstr(message, actionKey);
    if (!actionStart) return;

    actionStart += strlen(actionKey);
    const char* actionEnd = strchr(actionStart, '"');
    if (!actionEnd) return;

    size_t actionLen = actionEnd - actionStart;

    if (actionLen == 4 && strncmp(actionStart, "drag", 4) == 0) {
        // Initiate window drag
        GdkDisplay* display = gdk_display_get_default();
        GdkSeat* seat = gdk_display_get_default_seat(display);
        GdkDevice* pointer = gdk_seat_get_pointer(seat);

        int x, y;
        gdk_device_get_position(pointer, NULL, &x, &y);

        // Use lastButtonTime captured from button-press-event — Wayland
        // compositors validate the serial and reject GDK_CURRENT_TIME
        gtk_window_begin_move_drag(GTK_WINDOW(hw->window),
            GDK_BUTTON_PRIMARY, x, y, hw->lastButtonTime);
    } else if (actionLen == 12 && strncmp(actionStart, "double-click", 12) == 0) {
        // Toggle maximize
        if (gtk_window_is_maximized(GTK_WINDOW(hw->window))) {
            gtk_window_unmaximize(GTK_WINDOW(hw->window));
        } else {
            gtk_window_maximize(GTK_WINDOW(hw->window));
        }
    }
    // "no-drag" action is intentionally ignored
}

static gboolean is_bridge_token(const char* token) {
    if (!token || strlen(token) != HERMES_BRIDGE_TOKEN_LENGTH) return FALSE;
    for (const char* p = token; *p; p++) {
        if (!g_ascii_isxdigit(*p)) return FALSE;
    }
    return TRUE;
}

static void on_script_message_received(WebKitUserContentManager* manager,
                                        WebKitJavascriptResult* jsResult,
                                        gpointer user_data) {
    HermesWindow* hw = (HermesWindow*)user_data;

    JSCValue* value = webkit_javascript_result_get_js_value(jsResult);
    if (jsc_value_is_string(value)) {
        char* message = jsc_value_to_string(value);
        if (message) {
            // hermesHost is reachable from every frame; only the top frame's bridge holds the token.
            if (hw->bridgeToken && strncmp(message, hw->bridgeToken, HERMES_BRIDGE_TOKEN_LENGTH) == 0) {
                const char* body = message + HERMES_BRIDGE_TOKEN_LENGTH;
                // Intercept drag messages for custom titlebar
                if (hw->customTitleBar && strstr(body, "\"hermes-drag\"")) {
                    handle_drag_message(hw, body);
                } else if (hw->onWebMessage) {
                    hw->onWebMessage(body);
                }
            }
            g_free(message);
        }
    }
}

static gboolean on_context_menu(WebKitWebView* webView,
                                 WebKitContextMenu* contextMenu,
                                 GdkEvent* event,
                                 WebKitHitTestResult* hitTestResult,
                                 gpointer user_data) {
    // Return TRUE to suppress context menu
    return TRUE;
}

// ============================================================================
// Rounded Corner Drawing
// ============================================================================

#define HERMES_CORNER_RADIUS 12

static void draw_rounded_rect(cairo_t* cr, double x, double y, double w, double h, double r) {
    cairo_new_sub_path(cr);
    cairo_arc(cr, x + w - r, y + r, r, -G_PI_2, 0);
    cairo_arc(cr, x + w - r, y + h - r, r, 0, G_PI_2);
    cairo_arc(cr, x + r, y + h - r, r, G_PI_2, G_PI);
    cairo_arc(cr, x + r, y + r, r, G_PI, 3 * G_PI_2);
    cairo_close_path(cr);
}

static gboolean on_window_draw(GtkWidget* widget, cairo_t* cr, gpointer user_data) {
    if (gtk_window_is_maximized(GTK_WINDOW(widget))) {
        return FALSE;
    }

    int width = gtk_widget_get_allocated_width(widget);
    int height = gtk_widget_get_allocated_height(widget);

    // Clear to fully transparent
    cairo_set_source_rgba(cr, 0, 0, 0, 0);
    cairo_set_operator(cr, CAIRO_OPERATOR_SOURCE);
    cairo_paint(cr);

    // Clip to rounded rectangle
    draw_rounded_rect(cr, 0, 0, width, height, HERMES_CORNER_RADIUS);
    cairo_clip(cr);

    // Render GTK theme background within the clip
    cairo_set_operator(cr, CAIRO_OPERATOR_OVER);
    GtkStyleContext* style = gtk_widget_get_style_context(widget);
    gtk_render_background(style, cr, 0, 0, width, height);

    // Propagate draw to children
    gtk_container_propagate_draw(GTK_CONTAINER(widget),
        gtk_bin_get_child(GTK_BIN(widget)), cr);

    return TRUE;
}

static void on_screen_changed(GtkWidget* widget, GdkScreen* prev_screen, gpointer user_data) {
    GdkScreen* screen = gtk_widget_get_screen(widget);
    GdkVisual* rgba_visual = gdk_screen_get_rgba_visual(screen);
    if (rgba_visual) {
        gtk_widget_set_visual(widget, rgba_visual);
    }
}

// ============================================================================
// Custom URI Scheme Handler
// ============================================================================

static void finish_scheme_request(WebKitURISchemeRequest* request, GInputStream* stream, gint64 length,
                                  guint status, const char* reason, const char* contentType) {
    SoupMessageHeaders* headers = soup_message_headers_new(SOUP_MESSAGE_HEADERS_RESPONSE);
    soup_message_headers_append(headers, "Access-Control-Allow-Origin", "app://localhost");
    soup_message_headers_append(headers, "Access-Control-Allow-Methods", "GET, POST, OPTIONS");
    soup_message_headers_append(headers, "Access-Control-Allow-Headers", "Content-Type, Authorization");
    soup_message_headers_append(headers, "Access-Control-Allow-Credentials", "true");

    WebKitURISchemeResponse* response = webkit_uri_scheme_response_new(stream, length);
    webkit_uri_scheme_response_set_status(response, status, reason);
    webkit_uri_scheme_response_set_content_type(response, contentType);
    webkit_uri_scheme_response_set_http_headers(response, headers);

    webkit_uri_scheme_request_finish_with_response(request, response);
    g_object_unref(response);
}

static void on_uri_scheme_request(WebKitURISchemeRequest* request, gpointer user_data) {
    HermesWindow* hw = (HermesWindow*)user_data;
    const char* uri = webkit_uri_scheme_request_get_uri(request);

    int numBytes = 0;
    char* contentType = NULL;
    void* data = hw->onCustomScheme ? hw->onCustomScheme(uri, &numBytes, &contentType) : NULL;

    // A null buffer means the handler had no content; an empty one is a real, empty response.
    if (!data) {
        GInputStream* empty = g_memory_input_stream_new();
        finish_scheme_request(request, empty, 0, 404, "Not Found", "text/plain");
        g_object_unref(empty);
        return;
    }

    GInputStream* stream = g_memory_input_stream_new_from_data(data, numBytes, g_free);
    finish_scheme_request(request, stream, numBytes, 200, "OK", contentType ? contentType : "application/octet-stream");
    g_object_unref(stream);
    if (contentType) g_free(contentType);
}

static gboolean on_web_process_terminated(WebKitWebView* webView,
                                           WebKitWebProcessTerminationReason reason,
                                           gpointer userData) {
    HermesWindow* hw = (HermesWindow*)userData;
    if (hw->onWebViewCrash) {
        hw->onWebViewCrash();
    }
    return FALSE;
}

static void on_load_changed(WebKitWebView* webView, WebKitLoadEvent event, gpointer user_data) {
    if (event == WEBKIT_LOAD_FINISHED) {
        HermesWindow* hw = (HermesWindow*)user_data;
        if (hw->onPageLoaded) hw->onPageLoaded();
    }
}

// ============================================================================
// Window Creation
// ============================================================================

HermesWindow* hermes_window_new(const HermesWindowParams* params) {
    HermesWindow* hw = g_new0(HermesWindow, 1);

    // Store callbacks
    hw->onClosing = params->OnClosing;
    hw->onResized = params->OnResized;
    hw->onMoved = params->OnMoved;
    hw->onFocusIn = params->OnFocusIn;
    hw->onFocusOut = params->OnFocusOut;
    hw->onWebMessage = params->OnWebMessage;
    hw->onCustomScheme = params->OnCustomScheme;
    hw->onWebViewCrash = params->OnWebViewCrash;
    hw->onPageLoaded = params->OnPageLoaded;
    hw->customTitleBar = params->CustomTitleBar;
    hw->transparent = params->Transparent;
    hw->uiThreadId = (int64_t)pthread_self();

    // Store custom schemes
    hw->customSchemeCount = 0;
    for (int i = 0; i < 16 && params->CustomSchemeNames[i]; i++) {
        hw->customSchemes[i] = g_strdup(params->CustomSchemeNames[i]);
        hw->customSchemeCount++;
    }

    if (is_bridge_token(params->BridgeToken)) {
        hw->bridgeToken = g_strdup(params->BridgeToken);
    } else {
        fprintf(stderr, "[Hermes] Missing bridge token; web messages are disabled\n");
    }

    // Create main window
    hw->window = gtk_window_new(GTK_WINDOW_TOPLEVEL);

    if (g_accessoryMode) {
        gtk_window_set_skip_taskbar_hint(GTK_WINDOW(hw->window), TRUE);
    }

    if (params->Title) {
        gtk_window_set_title(GTK_WINDOW(hw->window), params->Title);
    }
    gtk_window_set_default_size(GTK_WINDOW(hw->window), params->Width, params->Height);

    // Position
    if (params->CenterOnScreen) {
        gtk_window_set_position(GTK_WINDOW(hw->window), GTK_WIN_POS_CENTER);
    } else if (params->UsePosition) {
        gtk_window_move(GTK_WINDOW(hw->window), params->X, params->Y);
    }

    // Chromeless (no decorations) - also enabled by CustomTitleBar
    if (params->Chromeless || params->CustomTitleBar) {
        gtk_window_set_decorated(GTK_WINDOW(hw->window), FALSE);

        // Rounded corners via RGBA visual + Cairo clipping
        GdkScreen* screen = gtk_widget_get_screen(hw->window);
        GdkVisual* rgba_visual = gdk_screen_get_rgba_visual(screen);
        if (rgba_visual) {
            gtk_widget_set_visual(hw->window, rgba_visual);
            gtk_widget_set_app_paintable(hw->window, TRUE);
            g_signal_connect(hw->window, "draw", G_CALLBACK(on_window_draw), hw);
            g_signal_connect(hw->window, "screen-changed", G_CALLBACK(on_screen_changed), hw);
            hw->hasRoundedCorners = TRUE;
        }

        // Edge resize handlers for undecorated windows — these fire in the
        // margin strip where no WebKit subsurface consumes pointer events
        if (params->Resizable) {
            gtk_widget_add_events(hw->window,
                GDK_POINTER_MOTION_MASK | GDK_BUTTON_PRESS_MASK);
            g_signal_connect(hw->window, "motion-notify-event",
                G_CALLBACK(on_edge_motion), hw);
            g_signal_connect(hw->window, "button-press-event",
                G_CALLBACK(on_edge_button_press), hw);
        }
    }

    // Transparent window support (when not already set up by chromeless block)
    if (params->Transparent && !hw->hasRoundedCorners) {
        GdkScreen* screen = gtk_widget_get_screen(hw->window);
        GdkVisual* rgba_visual = gdk_screen_get_rgba_visual(screen);
        if (rgba_visual) {
            gtk_widget_set_visual(hw->window, rgba_visual);
            gtk_widget_set_app_paintable(hw->window, TRUE);
            g_signal_connect(hw->window, "screen-changed", G_CALLBACK(on_screen_changed), hw);
        }
    }

    // Resizable
    gtk_window_set_resizable(GTK_WINDOW(hw->window), params->Resizable);

    // TopMost
    if (params->TopMost) {
        gtk_window_set_keep_above(GTK_WINDOW(hw->window), TRUE);
    }

    // Size constraints
    if (params->MinWidth > 0 || params->MinHeight > 0 ||
        params->MaxWidth > 0 || params->MaxHeight > 0) {
        GdkGeometry geometry = {0};
        GdkWindowHints hints = 0;

        if (params->MinWidth > 0 || params->MinHeight > 0) {
            geometry.min_width = params->MinWidth > 0 ? params->MinWidth : 1;
            geometry.min_height = params->MinHeight > 0 ? params->MinHeight : 1;
            hints |= GDK_HINT_MIN_SIZE;
        }
        if (params->MaxWidth > 0 || params->MaxHeight > 0) {
            geometry.max_width = params->MaxWidth > 0 ? params->MaxWidth : G_MAXINT;
            geometry.max_height = params->MaxHeight > 0 ? params->MaxHeight : G_MAXINT;
            hints |= GDK_HINT_MAX_SIZE;
        }

        gtk_window_set_geometry_hints(GTK_WINDOW(hw->window), NULL, &geometry, hints);
    }

    // Icon
    if (params->IconPath && params->IconPath[0]) {
        GError* error = NULL;
        if (!gtk_window_set_icon_from_file(GTK_WINDOW(hw->window), params->IconPath, &error)) {
            fprintf(stderr, "[Hermes] Failed to load icon: %s\n", error->message);
            g_error_free(error);
        }
    }

    // Wire up window events
    g_signal_connect(hw->window, "destroy", G_CALLBACK(on_window_destroyed), hw);
    g_signal_connect(hw->window, "delete-event", G_CALLBACK(on_window_delete), hw);
    g_signal_connect(hw->window, "configure-event", G_CALLBACK(on_window_configure), hw);
    g_signal_connect(hw->window, "focus-in-event", G_CALLBACK(on_window_focus_in), hw);
    g_signal_connect(hw->window, "focus-out-event", G_CALLBACK(on_window_focus_out), hw);

    // Capture button timestamps for Wayland compositor compatibility
    // (needed for begin_move_drag/begin_resize_drag which reject GDK_CURRENT_TIME)
    gtk_widget_add_events(hw->window, GDK_BUTTON_PRESS_MASK);
    g_signal_connect(hw->window, "button-press-event",
        G_CALLBACK(on_button_press_timestamp), hw);

    // Create container
    hw->container = gtk_box_new(GTK_ORIENTATION_VERTICAL, 0);

    // Create UserContentManager for script message handling
    hw->userContentManager = webkit_user_content_manager_new();
    webkit_user_content_manager_register_script_message_handler(hw->userContentManager, "hermesHost");
    g_signal_connect(hw->userContentManager, "script-message-received::hermesHost",
                     G_CALLBACK(on_script_message_received), hw);

    // Create WebView
    hw->webView = webkit_web_view_new_with_user_content_manager(hw->userContentManager);

    // WebView crash detection
    g_signal_connect(hw->webView, "web-process-terminated",
                     G_CALLBACK(on_web_process_terminated), hw);

    // Page load notification (used for JS accelerator injection)
    g_signal_connect(hw->webView, "load-changed",
                     G_CALLBACK(on_load_changed), hw);

    // Register custom URI schemes
    WebKitWebContext* context = webkit_web_view_get_context(WEBKIT_WEB_VIEW(hw->webView));
    WebKitSecurityManager* securityManager = webkit_web_context_get_security_manager(context);

    for (int i = 0; i < hw->customSchemeCount; i++) {
        const char* scheme = hw->customSchemes[i];
        webkit_security_manager_register_uri_scheme_as_secure(securityManager, scheme);
        webkit_security_manager_register_uri_scheme_as_cors_enabled(securityManager, scheme);
        webkit_web_context_register_uri_scheme(context, scheme, on_uri_scheme_request, hw, NULL);
    }

    // Configure WebView settings
    WebKitSettings* settings = webkit_web_view_get_settings(WEBKIT_WEB_VIEW(hw->webView));
    webkit_settings_set_enable_developer_extras(settings, params->DevToolsEnabled);
    webkit_settings_set_javascript_can_access_clipboard(settings, TRUE);
    webkit_settings_set_enable_javascript(settings, TRUE);
    webkit_settings_set_enable_write_console_messages_to_stdout(settings, TRUE);

    // Transparent WebView background for rounded corners or transparent windows
    if (hw->hasRoundedCorners || hw->transparent) {
        GdkRGBA transparent_bg = { 0.0, 0.0, 0.0, 0.0 };
        webkit_web_view_set_background_color(WEBKIT_WEB_VIEW(hw->webView), &transparent_bg);
    }

    // Disable context menu if requested
    if (!params->ContextMenuEnabled) {
        g_signal_connect(hw->webView, "context-menu", G_CALLBACK(on_context_menu), hw);
    }

    // Inject JavaScript bridge; the token and handler stay in the closure, off every global.
    char* bridgeScript = g_strdup_printf(
        "(function() {\n"
        "    console.log('[Hermes JS] Bridge script injecting...');\n"
        "    var token = '%s';\n"
        "    var host = window.webkit.messageHandlers.hermesHost;\n"
        "    var callbacks = [];\n"
        "    window.__hermesDispatchMessage = function(message) {\n"
        "        callbacks.forEach(function(cb) { cb(message); });\n"
        "    };\n"
        "    window.external = {\n"
        "        sendMessage: function(message) {\n"
        "            console.log('[Hermes JS] sendMessage called:', message.substring(0, 100));\n"
        "            host.postMessage(token + message);\n"
        "        },\n"
        "        receiveMessage: function(callback) {\n"
        "            console.log('[Hermes JS] receiveMessage callback registered');\n"
        "            callbacks.push(callback);\n"
        "        }\n"
        "    };\n"
        "    console.log('[Hermes JS] Bridge ready');\n"
        "})();\n",
        hw->bridgeToken ? hw->bridgeToken : "");

    WebKitUserScript* userScript = webkit_user_script_new(
        bridgeScript,
        WEBKIT_USER_CONTENT_INJECT_TOP_FRAME,
        WEBKIT_USER_SCRIPT_INJECT_AT_DOCUMENT_START,
        NULL, NULL);
    webkit_user_content_manager_add_script(hw->userContentManager, userScript);
    webkit_user_script_unref(userScript);
    g_free(bridgeScript);

    // Inject drag detection script for custom titlebar
    if (hw->customTitleBar) {
        const char* dragScript =
            "(function() {\n"
            "    var interactiveTags = {BUTTON:1, INPUT:1, SELECT:1, TEXTAREA:1, A:1};\n"
            "    function __hermesIsDragRegion(el) {\n"
            "        while (el) {\n"
            "            if (interactiveTags[el.tagName]) return false;\n"
            "            var style = window.getComputedStyle(el);\n"
            "            var region = style.getPropertyValue('-webkit-app-region') ||\n"
            "                         style.getPropertyValue('app-region');\n"
            "            if (region === 'no-drag') return false;\n"
            "            if (region === 'drag') return true;\n"
            "            if (el.classList) {\n"
            "                if (el.classList.contains('hermes-no-drag') || el.classList.contains('no-drag')) return false;\n"
            "                if (el.classList.contains('hermes-menu-bar') || el.classList.contains('hermes-window-controls')) return false;\n"
            "                if (el.classList.contains('hermes-menu-dropdown')) return false;\n"
            "            }\n"
            "            if (el.classList && el.classList.contains('hermes-title-bar')) return true;\n"
            "            if (el.hasAttribute && el.hasAttribute('data-hermes-drag')) return true;\n"
            "            el = el.parentElement;\n"
            "        }\n"
            "        return false;\n"
            "    }\n"
            "    var lastClickTime = 0;\n"
            "    var doubleClickThreshold = 500;\n"
            "    document.addEventListener('mousedown', function(e) {\n"
            "        if (e.button !== 0) return;\n"
            "        if (!__hermesIsDragRegion(e.target)) return;\n"
            "        var now = Date.now();\n"
            "        if (now - lastClickTime < doubleClickThreshold) {\n"
            "            window.external.sendMessage(JSON.stringify({type:'hermes-drag', action:'double-click'}));\n"
            "            lastClickTime = 0;\n"
            "        } else {\n"
            "            window.external.sendMessage(JSON.stringify({type:'hermes-drag', action:'drag'}));\n"
            "            lastClickTime = now;\n"
            "        }\n"
            "    });\n"
            "})();\n";

        WebKitUserScript* dragUserScript = webkit_user_script_new(
            dragScript,
            WEBKIT_USER_CONTENT_INJECT_TOP_FRAME,
            WEBKIT_USER_SCRIPT_INJECT_AT_DOCUMENT_END,
            NULL, NULL);
        webkit_user_content_manager_add_script(hw->userContentManager, dragUserScript);
        webkit_user_script_unref(dragUserScript);
    }

    // Inset the WebView's input region so pointer events near the window edges
    // pass through to the parent GTK window surface. This allows:
    // - Wayland: GTK CSD resize grips to receive events (WebKit subsurface
    //   would otherwise consume them)
    // - Undecorated windows: our custom edge-detect resize handlers to fire
    // The WebView still renders edge-to-edge with no visible border.
    if (params->Resizable) {
        gboolean needs_input_inset = FALSE;

        if (params->Chromeless || params->CustomTitleBar) {
            needs_input_inset = TRUE;
        }

#ifdef GDK_WINDOWING_WAYLAND
        if (!needs_input_inset && GDK_IS_WAYLAND_DISPLAY(gdk_display_get_default())) {
            needs_input_inset = TRUE;
        }
#endif

        if (needs_input_inset) {
            g_signal_connect(hw->webView, "size-allocate",
                G_CALLBACK(on_webview_size_allocate), hw);
        }
    }

    // Add WebView to container
    gtk_box_pack_start(GTK_BOX(hw->container), hw->webView, TRUE, TRUE, 0);
    gtk_container_add(GTK_CONTAINER(hw->window), hw->container);

    return hw;
}

void hermes_window_destroy(HermesWindow* hw) {
    if (!hw) return;

    // Free custom scheme strings
    for (int i = 0; i < hw->customSchemeCount; i++) {
        g_free(hw->customSchemes[i]);
    }
    g_free(hw->bridgeToken);

    // Destroy GTK widgets (this will also destroy children)
    if (hw->window) {
        gtk_widget_destroy(hw->window);
    }

    // The WebView holds its own reference, so this one is ours; its script message handler points at hw.
    if (hw->userContentManager) {
        g_signal_handlers_disconnect_by_data(hw->userContentManager, hw);
        g_object_unref(hw->userContentManager);
    }

    g_free(hw);
}

// ============================================================================
// Window Lifecycle (Exports)
// ============================================================================

void* Hermes_Window_Create(const HermesWindowParams* params) {
    return hermes_window_new(params);
}

void Hermes_Window_Show(void* window) {
    HermesWindow* hw = (HermesWindow*)window;
    if (!hw || !hw->window) return;

    hw->isShown = TRUE;
    gtk_widget_show_all(hw->window);

    // Reassert resizability after widget realization,
    // as widget packing or geometry hints may override it
    if (gtk_window_get_resizable(GTK_WINDOW(hw->window)) == FALSE) {
        gtk_window_set_resizable(GTK_WINDOW(hw->window), TRUE);
    }
}

void Hermes_Window_Hide(void* window) {
    HermesWindow* hw = (HermesWindow*)window;
    if (!hw || !hw->window) return;

    gtk_widget_hide(hw->window);
}

void Hermes_Window_Close(void* window) {
    HermesWindow* hw = (HermesWindow*)window;
    if (!hw) return;

    // The idle owns a reference, so the widget stays valid if hermes_window_destroy runs before the
    // idle does; destroying an already destroyed widget is then harmless. The destroy handler ends the
    // loop, so there is no separate quit to schedule.
    if (hw->window) {
        g_idle_add_full(G_PRIORITY_DEFAULT_IDLE, close_widget_idle, g_object_ref(hw->window), g_object_unref);
    }
}

void Hermes_Window_WaitForClose(void* window) {
    HermesWindow* hw = (HermesWindow*)window;
    if (!hw || !hw->window) return;

    Hermes_Window_Show(window);

    HermesWindow* outerLoopWindow = g_loopWindow;
    g_loopWindow = hw;
    gtk_main();
    g_loopWindow = outerLoopWindow;
}

void Hermes_Window_Destroy(void* window) {
    hermes_window_destroy((HermesWindow*)window);
}

// ============================================================================
// Window Properties - Getters
// ============================================================================

void Hermes_Window_GetTitle(void* window, char* buffer, int bufferSize) {
    HermesWindow* hw = (HermesWindow*)window;
    if (!buffer || bufferSize <= 0) return;
    if (!hw || !hw->window) {
        buffer[0] = '\0';
        return;
    }

    const char* title = gtk_window_get_title(GTK_WINDOW(hw->window));
    if (title) {
        strncpy(buffer, title, bufferSize - 1);
        buffer[bufferSize - 1] = '\0';
    } else {
        buffer[0] = '\0';
    }
}

void Hermes_Window_GetSize(void* window, int* width, int* height) {
    HermesWindow* hw = (HermesWindow*)window;
    if (!hw || !hw->window) return;

    gtk_window_get_size(GTK_WINDOW(hw->window), width, height);
}

void Hermes_Window_GetPosition(void* window, int* x, int* y) {
    HermesWindow* hw = (HermesWindow*)window;
    if (!hw || !hw->window) return;

    gtk_window_get_position(GTK_WINDOW(hw->window), x, y);
}

bool Hermes_Window_GetIsMaximized(void* window) {
    HermesWindow* hw = (HermesWindow*)window;
    if (!hw || !hw->window) return false;

    return gtk_window_is_maximized(GTK_WINDOW(hw->window));
}

bool Hermes_Window_GetIsMinimized(void* window) {
    HermesWindow* hw = (HermesWindow*)window;
    if (!hw || !hw->window) return false;

    GdkWindow* gdkWindow = gtk_widget_get_window(hw->window);
    if (!gdkWindow) return false;

    GdkWindowState state = gdk_window_get_state(gdkWindow);
    return (state & GDK_WINDOW_STATE_ICONIFIED) != 0;
}

int64_t Hermes_Window_GetUIThreadId(void* window) {
    HermesWindow* hw = (HermesWindow*)window;
    if (!hw) return 0;
    return hw->uiThreadId;
}

// ============================================================================
// Window Properties - Setters
// ============================================================================

void Hermes_Window_SetTitle(void* window, const char* title) {
    HermesWindow* hw = (HermesWindow*)window;
    if (!hw || !hw->window) return;

    gtk_window_set_title(GTK_WINDOW(hw->window), title);
}

void Hermes_Window_SetSize(void* window, int width, int height) {
    HermesWindow* hw = (HermesWindow*)window;
    if (!hw || !hw->window) return;

    gtk_window_resize(GTK_WINDOW(hw->window), width, height);
}

void Hermes_Window_SetPosition(void* window, int x, int y) {
    HermesWindow* hw = (HermesWindow*)window;
    if (!hw || !hw->window) return;

    gtk_window_move(GTK_WINDOW(hw->window), x, y);
}

void Hermes_Window_SetIsMaximized(void* window, bool maximized) {
    HermesWindow* hw = (HermesWindow*)window;
    if (!hw || !hw->window) return;

    if (maximized) {
        gtk_window_maximize(GTK_WINDOW(hw->window));
    } else {
        gtk_window_unmaximize(GTK_WINDOW(hw->window));
    }
}

void Hermes_Window_SetIsMinimized(void* window, bool minimized) {
    HermesWindow* hw = (HermesWindow*)window;
    if (!hw || !hw->window) return;

    if (minimized) {
        gtk_window_iconify(GTK_WINDOW(hw->window));
    } else {
        gtk_window_deiconify(GTK_WINDOW(hw->window));
    }
}

// ============================================================================
// WebView Operations
// ============================================================================

void Hermes_Window_NavigateToUrl(void* window, const char* url) {
    HermesWindow* hw = (HermesWindow*)window;
    if (!hw || !hw->webView || !url) return;

    webkit_web_view_load_uri(WEBKIT_WEB_VIEW(hw->webView), url);
}

void Hermes_Window_NavigateToString(void* window, const char* html) {
    HermesWindow* hw = (HermesWindow*)window;
    if (!hw || !hw->webView || !html) return;

    webkit_web_view_load_html(WEBKIT_WEB_VIEW(hw->webView), html, "about:blank");
}

void Hermes_Window_SendWebMessage(void* window, const char* message) {
    HermesWindow* hw = (HermesWindow*)window;
    if (!hw || !hw->webView || !message) return;

    // Escape message for JavaScript
    GString* escaped = g_string_new(NULL);
    for (const char* p = message; *p; p++) {
        switch (*p) {
            case '\\': g_string_append(escaped, "\\\\"); break;
            case '"':  g_string_append(escaped, "\\\""); break;
            case '\n': g_string_append(escaped, "\\n"); break;
            case '\r': g_string_append(escaped, "\\r"); break;
            case '\t': g_string_append(escaped, "\\t"); break;
            default:   g_string_append_c(escaped, *p); break;
        }
    }

    char* script = g_strdup_printf(
        "if(window.__hermesDispatchMessage) window.__hermesDispatchMessage(\"%s\");",
        escaped->str);
    g_string_free(escaped, TRUE);

    webkit_web_view_run_javascript(WEBKIT_WEB_VIEW(hw->webView), script, NULL, NULL, NULL);
    g_free(script);
}

void Hermes_Window_RegisterCustomScheme(void* window, const char* scheme) {
    HermesWindow* hw = (HermesWindow*)window;
    if (!hw || !hw->webView || !scheme || hw->customSchemeCount >= 16) return;

    // Check if already registered
    for (int i = 0; i < hw->customSchemeCount; i++) {
        if (strcmp(hw->customSchemes[i], scheme) == 0) {
            return; // Already registered
        }
    }

    hw->customSchemes[hw->customSchemeCount++] = g_strdup(scheme);

    // Register with WebKit context
    WebKitWebContext* context = webkit_web_view_get_context(WEBKIT_WEB_VIEW(hw->webView));
    WebKitSecurityManager* securityManager = webkit_web_context_get_security_manager(context);

    webkit_security_manager_register_uri_scheme_as_secure(securityManager, scheme);
    webkit_security_manager_register_uri_scheme_as_cors_enabled(securityManager, scheme);
    webkit_web_context_register_uri_scheme(context, scheme, on_uri_scheme_request, hw, NULL);
}

void Hermes_Window_RunJavascript(void* window, const char* script) {
    HermesWindow* hw = (HermesWindow*)window;
    if (!hw || !hw->webView || !script) return;

    webkit_web_view_run_javascript(WEBKIT_WEB_VIEW(hw->webView), script, NULL, NULL, NULL);
}

// ============================================================================
// Threading
// ============================================================================

typedef struct {
    InvokeCallback callback;
    GMutex mutex;
    GCond cond;
    gboolean done;
} InvokeContext;

static gboolean invoke_on_main(gpointer user_data) {
    InvokeContext* ctx = (InvokeContext*)user_data;

    if (ctx->callback) {
        ctx->callback();
    }

    g_mutex_lock(&ctx->mutex);
    ctx->done = TRUE;
    g_cond_signal(&ctx->cond);
    g_mutex_unlock(&ctx->mutex);

    return G_SOURCE_REMOVE;
}

void Hermes_Window_Invoke(void* window, InvokeCallback callback) {
    if (!callback) return;

    // Check if we're already on the main thread
    if (pthread_equal(pthread_self(), g_uiThreadId)) {
        callback();
        return;
    }

    InvokeContext ctx = { .callback = callback, .done = FALSE };
    g_mutex_init(&ctx.mutex);
    g_cond_init(&ctx.cond);

    g_idle_add(invoke_on_main, &ctx);

    // Wait for completion
    g_mutex_lock(&ctx.mutex);
    while (!ctx.done) {
        g_cond_wait(&ctx.cond, &ctx.mutex);
    }
    g_mutex_unlock(&ctx.mutex);

    g_mutex_clear(&ctx.mutex);
    g_cond_clear(&ctx.cond);
}

// About one frame.
#define HERMES_INVOKE_MAX_WAIT_MS 16

typedef struct {
    InvokeCallback callback;
    gboolean ran;
    int sources;
} PendingInvoke;

static gboolean run_pending_invoke(gpointer user_data) {
    PendingInvoke* pending = (PendingInvoke*)user_data;
    if (!pending->ran) {
        pending->ran = TRUE;
        pending->callback();
    }
    return G_SOURCE_REMOVE;
}

static void release_pending_invoke(gpointer user_data) {
    PendingInvoke* pending = (PendingInvoke*)user_data;
    if (--pending->sources == 0) g_free(pending);
}

void Hermes_Window_BeginInvoke(void* window, InvokeCallback callback) {
    if (!callback) return;

    PendingInvoke* pending = g_new0(PendingInvoke, 1);
    pending->callback = callback;
    pending->sources = 2;

    // Idle lets drawing go first, but messages from a busy page would hold it back forever without the timeout.
    // Always deferred, even on the main thread: the managed invoke queue posts from inside its own drain.
    g_idle_add_full(G_PRIORITY_DEFAULT_IDLE, run_pending_invoke, pending, release_pending_invoke);
    g_timeout_add_full(G_PRIORITY_DEFAULT, HERMES_INVOKE_MAX_WAIT_MS, run_pending_invoke, pending, release_pending_invoke);
}

// ============================================================================
// Memory Management
// ============================================================================

void Hermes_Free(void* ptr) {
    g_free(ptr);
}

void Hermes_FreeStringArray(char** array, int count) {
    if (!array) return;
    for (int i = 0; i < count; i++) {
        g_free(array[i]);
    }
    g_free(array);
}
