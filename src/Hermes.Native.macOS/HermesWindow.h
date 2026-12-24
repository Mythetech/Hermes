// Copyright (c) Mythetech. Licensed under the MIT License.
#ifndef HERMES_WINDOW_H
#define HERMES_WINDOW_H

#import <Cocoa/Cocoa.h>
#import <WebKit/WebKit.h>
#import "HermesTypes.h"
#import "HermesWebView.h"

@class HermesWindowDelegate;
@class HermesUiDelegate;
@class HermesUrlSchemeHandler;

/// The NSWindow every Hermes window is built on. A key press the page leaves unhandled does not beep.
@interface HermesNSWindow : NSWindow
@end

/// HermesNSWindow that allows borderless windows to become key (accept keyboard input).
@interface HermesKeyableWindow : HermesNSWindow
@end

@interface HermesWindow : NSObject

@property (nonatomic, strong) NSWindow* window;
@property (nonatomic, strong) HermesWebView* webView;
@property (nonatomic, strong) WKWebViewConfiguration* webViewConfiguration;
@property (nonatomic, strong) HermesWindowDelegate* windowDelegate;
@property (nonatomic, strong) HermesUiDelegate* uiDelegate;
@property (nonatomic, strong) NSMutableArray<HermesUrlSchemeHandler*>* schemeHandlers;
@property (nonatomic, strong) NSMutableArray<NSString*>* pendingSchemes;

// Callbacks
@property (nonatomic, assign) ClosingCallback onClosing;
@property (nonatomic, assign) ResizedCallback onResized;
@property (nonatomic, assign) MovedCallback onMoved;
@property (nonatomic, assign) FocusCallback onFocusIn;
@property (nonatomic, assign) FocusCallback onFocusOut;
@property (nonatomic, assign) WebMessageCallback onWebMessage;
@property (nonatomic, assign) CustomSchemeCallback onCustomScheme;
@property (nonatomic, assign) WebViewCrashCallback onWebViewCrash;
@property (nonatomic, assign) DragEndedCallback onDragEnded;

// State
@property (nonatomic, assign) int64_t uiThreadId;
@property (nonatomic, assign) BOOL isRunning;
@property (nonatomic, assign) BOOL isClosed;
@property (nonatomic, assign) NSRect premaximizedFrame;
@property (nonatomic, assign) BOOL devToolsEnabled;
@property (nonatomic, assign) BOOL customTitleBar;
@property (nonatomic, assign) BOOL transparent;
@property (nonatomic, assign) BOOL dragDrop;
@property (nonatomic, copy) NSString* dragDropScript;
@property (nonatomic, copy) NSArray<NSString*>* dropCustomTypes;

// Drag tracking (hybrid approach - JS informs about no-drag regions)
@property (nonatomic, strong) id mouseDownMonitor;
@property (nonatomic, strong) id mouseDragMonitor;
@property (nonatomic, assign) BOOL isDragging;
@property (nonatomic, assign) BOOL potentialDrag;
@property (nonatomic, assign) BOOL mouseIsDown;
@property (nonatomic, assign) NSPoint dragStartWindowOrigin;
@property (nonatomic, assign) NSPoint dragStartMouseLocation;
@property (nonatomic, assign) NSTimeInterval lastClickTime;
@property (nonatomic, assign) NSPoint lastClickLocation;
@property (nonatomic, assign) BOOL clickIsInNoDragRegion;

// Native drag source: the latest left mouse event of a press in this window, while the press lasts
@property (nonatomic, strong) id dragEventMonitor;
@property (nonatomic, strong) NSEvent* lastMouseEvent;

// Initialization
- (instancetype)initWithParams:(const HermesWindowParams*)params;

// Lifecycle
- (void)show;
- (void)hide;
/// Asks onClosing, as the close button does, and closes the window if it agrees.
- (void)close;
- (void)waitForClose;

/// The window whose waitForClose is running the application run loop, or nil when none is.
+ (HermesWindow*)runLoopWindow;

/// Makes waitForClose return if this window is the one running the run loop. Called when the window closes.
- (void)endRunLoop;

/// Closes the window for an application quit request, which ends its run loop unless onClosing refuses.
- (void)closeForQuit;

// Properties
- (NSString*)title;
- (void)setTitle:(NSString*)title;
- (void)getSize:(int*)width height:(int*)height;
- (void)setWidth:(int)width height:(int)height;
- (void)getPosition:(int*)x y:(int*)y;
- (void)setPositionX:(int)x y:(int)y;
- (BOOL)isMaximized;
- (void)setIsMaximized:(BOOL)maximized;
- (BOOL)isMinimized;
- (void)setIsMinimized:(BOOL)minimized;
- (void)setTheme:(WindowTheme)theme;

// WebView
- (void)navigateToUrl:(NSString*)url;
- (void)navigateToString:(NSString*)html;
- (void)sendWebMessage:(NSString*)message;
- (void)registerCustomScheme:(NSString*)scheme;

// Threading
- (void)invoke:(InvokeCallback)callback;
- (void)beginInvoke:(InvokeCallback)callback;

// Internal
- (void)attachWebView;
- (CGFloat)convertYFromTopLeft:(CGFloat)y height:(CGFloat)height;
- (CGFloat)convertYToTopLeft:(CGFloat)y height:(CGFloat)height;

// Drag support
- (void)setupDragMonitors;
- (void)teardownDragMonitors;

/// Starts a native drag from the left-button press in progress in this window. Returns NO when there is none.
- (BOOL)startDragWithPackage:(const HermesNativePackage*)package;

/// Ends drag and drop for a closing window: an active drag ends as canceled and the event monitor goes.
- (void)endDragAndDrop;

@end

#endif // HERMES_WINDOW_H
