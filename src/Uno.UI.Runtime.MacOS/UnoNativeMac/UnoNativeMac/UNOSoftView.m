//
//  UNOSoftView.m
//

#import "UNOSoftView.h"
#import "UNOWindow.h"
#import "UnoNativeMac.h"
#import "UNODragDrop.h"

static BOOL is_control_text(NSString *text) {
    if (text.length == 0) {
        return NO;
    }
    for (NSUInteger i = 0; i < text.length; i++) {
        unichar c = [text characterAtIndex:i];
        if (c >= 0x20 && c != 0x7F) {
            return NO;
        }
    }
    return YES;
}

@implementation UNOSoftView {
    NSMutableAttributedString *_markedText;
    NSRange _markedRange;
    NSRange _selectedRange;
    NSTextInputContext *_imeInputContext;
    BOOL _keyEventHandledByIME;
    SEL _keyCommand;
    BOOL _interpretingKeyBindings;
}

- (instancetype)initWithFrame:(NSRect)frameRect {
    self = [super initWithFrame:frameRect];
    if (self) {
        _markedText = [[NSMutableAttributedString alloc] init];
        _markedRange = NSMakeRange(NSNotFound, 0);
        _selectedRange = NSMakeRange(0, 0);
        _imeActive = NO;
        // Layer-backed view: the layer caches the last drawn frame, avoiding the
        // pre-drawRect background clear that otherwise causes a flash during live resize.
        self.wantsLayer = YES;
        // Redraw only when the view is explicitly invalidated (uno_window_invalidate sets
        // needsDisplay each frame). Between invalidations the existing layer contents stay
        // visible; UNOWindow's windowWillStartLiveResize pins layerContentsPlacement to
        // top-left so any brief stretch is anchored correctly.
        self.layerContentsRedrawPolicy = NSViewLayerContentsRedrawOnSetNeedsDisplay;
    }
    return self;
}

// Match UNOMetalFlippedView: origin at top-left, so native subview frames placed by
// managed code (uno_native_arrange) and CAShapeLayer clip masks applied by
// uno_window_clip_view_svg use the same top-left coordinate system as the managed side.
- (BOOL)isFlipped {
    return YES;
}

- (BOOL)acceptsFirstResponder {
    return YES;
}

- (void)drawRect:(NSRect)dirtyRect
{
    NSSize bounds = self.bounds.size;
    double width = bounds.width;
    double height = bounds.height;
#if DEBUG
    NSLog (@"drawRect: window %p width %f height %f", self.window, width, height);
#endif
    CGFloat scale = self.window ? self.window.backingScaleFactor : 1.0;

    int size = 0;
    int rowBytes = 0;
    void *data = nil;
    // call managed code
    uno_get_soft_draw_callback()((__bridge void*) self.window, width, height, &data, &rowBytes, &size);
    if (size == 0) {
        return;
    }

    CGDataProviderRef provider = CGDataProviderCreateWithData(NULL, data, size, NULL);
    CGColorSpaceRef colorspace = CGColorSpaceCreateDeviceRGB();
    CGImageRef image = CGImageCreate(width * scale,
                                     height * scale,
                                     /* bitsPerComponent */ 8,
                                     /* bitsPerPixel */ 32,
                                     /* bytesPerRow */ rowBytes,
                                     colorspace,
                                     /* CGBitmapInfo */ kCGBitmapByteOrder32Big | kCGImageAlphaPremultipliedLast,
                                     provider,
                                     /* const CGFloat *decode */ NULL,
                                     /* shouldInterpolate */ FALSE,
                                     kCGRenderingIntentDefault);
#if DEBUG_SCREENSHOT
    CFURLRef url = (__bridge CFURLRef)[NSURL fileURLWithPath:@"/Users/poupou/native.jpeg"];
    CGImageDestinationRef destination = CGImageDestinationCreateWithURL(url, kUTTypePNG, 1, NULL);
    CGImageDestinationAddImage(destination, image, nil);
    if (!CGImageDestinationFinalize(destination)) {
        NSLog(@"Failed to write image %p to %@", image, url);
    }
    CFRelease(destination);
#endif

    CGContextRef ctx = NSGraphicsContext.currentContext.CGContext;
    CGContextSaveGState(ctx);
    CGContextTranslateCTM(ctx, 0, height);
    CGContextScaleCTM(ctx, 1, -1);
    CGContextDrawImage(ctx, CGRectMake(0, 0, width, height), image);
    CGContextRestoreGState(ctx);

    CGImageRelease(image);
    CGColorSpaceRelease(colorspace);
    CGDataProviderRelease(provider);
}

- (void)setFrameSize:(NSSize)newSize
{
#if DEBUG
    NSLog(@"setFrameSize: %p %f x %f", self.window, newSize.width, newSize.height);
#endif
    [super setFrameSize:newSize];
    uno_get_resize_callback()((__bridge void*) self.window, newSize.width, newSize.height);
}

// Override inputContext to ensure we always have a valid NSTextInputContext
// when IME is active, so the input method system can intercept key events.
- (NSTextInputContext *)inputContext {
    if (_interpretingKeyBindings) {
        // Without an input context, NSResponder's interpretKeyEvents: asks the key bindings alone.
        return nil;
    }
    if (_imeActive) {
        if (!_imeInputContext) {
            _imeInputContext = [[NSTextInputContext alloc] initWithClient:self];
        }
        return _imeInputContext;
    }
    return [super inputContext];
}

// When IME is active, route key events through the text input system.
// _keyEventHandledByIME tracks whether insertText:/setMarkedText: was called.
- (void)keyDown:(NSEvent *)event {
    if (_imeActive) {
        _keyEventHandledByIME = NO;
        _keyCommand = NULL;
        NSTextInputContext *ctx = self.inputContext;
        if (ctx) {
            [ctx handleEvent:event];
        } else {
            [self interpretKeyEvents:@[event]];
        }
#if DEBUG
        NSLog(@"UNOSoftView keyDown: inputContext=%p handledByIME=%s event=%@",
              ctx, _keyEventHandledByIME ? "YES" : "NO", event);
#endif
    }
    // If not IME active, UNOWindow.sendEvent: handles the key event directly
}

#pragma mark - NSTextInputClient

// The key bindings hand typed text to this NSResponder method when they run without an input context. NSResponder's
// own beeps, as no responder here takes text that way.
- (void)insertText:(id)string {
    [self insertText:string replacementRange:NSMakeRange(NSNotFound, 0)];
}

- (void)insertText:(id)string replacementRange:(NSRange)replacementRange {
    if (_interpretingKeyBindings) {
        return;
    }

    NSString *text;
    if ([string isKindOfClass:[NSAttributedString class]]) {
        text = [(NSAttributedString *)string string];
    } else {
        text = (NSString *)string;
    }

    // A key bound to no command, such as a PC keyboard's menu key, comes here with the control code it carries
    // (0x10). That types no text: leave the key to the key down processing, as without an input method.
    if (![self hasMarkedText] && is_control_text(text)) {
        return;
    }
    _keyEventHandledByIME = YES;

#if DEBUG
    NSLog(@"UNOSoftView insertText: '%@' replacementRange: {%lu, %lu}", text, (unsigned long)replacementRange.location, (unsigned long)replacementRange.length);
#endif

    // Clear marked text
    [_markedText setAttributedString:[[NSAttributedString alloc] init]];
    _markedRange = NSMakeRange(NSNotFound, 0);

    ime_insert_text_callback_fn_ptr callback = uno_get_ime_insert_text_callback();
    if (callback && text.length > 0) {
        unichar *buffer = malloc(sizeof(unichar) * text.length);
        [text getCharacters:buffer range:NSMakeRange(0, text.length)];
        callback((UNOWindow *)self.window, buffer, (int32_t)text.length);
        free(buffer);
    }
}

- (void)setMarkedText:(id)string selectedRange:(NSRange)selectedRange replacementRange:(NSRange)replacementRange {
    if (_interpretingKeyBindings) {
        return;
    }
    _keyEventHandledByIME = YES;

    NSString *text;
    if ([string isKindOfClass:[NSAttributedString class]]) {
        text = [(NSAttributedString *)string string];
        [_markedText setAttributedString:(NSAttributedString *)string];
    } else {
        text = (NSString *)string;
        [_markedText setAttributedString:[[NSAttributedString alloc] initWithString:text]];
    }

    if (text.length > 0) {
        _markedRange = NSMakeRange(0, text.length);
    } else {
        _markedRange = NSMakeRange(NSNotFound, 0);
    }
    _selectedRange = selectedRange;

#if DEBUG
    NSLog(@"UNOSoftView setMarkedText: '%@' selectedRange: {%lu, %lu}", text, (unsigned long)selectedRange.location, (unsigned long)selectedRange.length);
#endif

    ime_set_marked_text_callback_fn_ptr callback = uno_get_ime_set_marked_text_callback();
    if (callback) {
        unichar *buffer = NULL;
        if (text.length > 0) {
            buffer = malloc(sizeof(unichar) * text.length);
            [text getCharacters:buffer range:NSMakeRange(0, text.length)];
        }
        callback((UNOWindow *)self.window, buffer, (int32_t)text.length, (int32_t)selectedRange.location, (int32_t)selectedRange.length);
        if (buffer) free(buffer);
    }
}

- (void)unmarkText {
#if DEBUG
    NSLog(@"UNOSoftView unmarkText");
#endif
    [_markedText setAttributedString:[[NSAttributedString alloc] init]];
    _markedRange = NSMakeRange(NSNotFound, 0);

    ime_unmark_text_callback_fn_ptr callback = uno_get_ime_unmark_text_callback();
    if (callback) {
        callback((UNOWindow *)self.window);
    }
}

- (BOOL)hasMarkedText {
    return _markedRange.location != NSNotFound && _markedRange.length > 0;
}

- (NSRange)markedRange {
    return _markedRange;
}

- (NSRange)selectedRange {
    return _selectedRange;
}

- (NSRect)firstRectForCharacterRange:(NSRange)range actualRange:(nullable NSRangePointer)actualRange {
    ime_get_caret_rect_callback_fn_ptr callback = uno_get_ime_get_caret_rect_callback();
    if (callback) {
        double x = 0, y = 0, w = 0, h = 0;
        callback((UNOWindow *)self.window, &x, &y, &w, &h);
        // Convert from view coordinates to screen coordinates
        NSRect viewRect = NSMakeRect(x, y, w, h);
        NSRect windowRect = [self convertRect:viewRect toView:nil];
        NSRect screenRect = [self.window convertRectToScreen:windowRect];
        return screenRect;
    }
    return NSZeroRect;
}

- (NSUInteger)characterIndexForPoint:(NSPoint)point {
    return NSNotFound;
}

- (nullable NSAttributedString *)attributedSubstringForProposedRange:(NSRange)range actualRange:(nullable NSRangePointer)actualRange {
    return nil;
}

- (NSArray<NSAttributedStringKey> *)validAttributesForMarkedText {
    return @[];
}

- (void)doCommandBySelector:(SEL)selector {
    // Editor commands (moveLeft:, deleteBackward:, ...) are performed by the managed key processing. Calling super
    // would beep for every one of them, since no responder here implements them; keep the command to tell, once the
    // managed side is done, whether a native text field would have answered the key with the error sound.
    _keyCommand = selector;
}

// A native text field beeps for a key that AppKit maps to a command no text view or window implements: noop: for an
// unbound function key (F1, F2, ...), for instance.
- (BOOL)keyEventIsUnboundCommand {
    return _keyCommand != NULL
        && ![NSTextView instancesRespondToSelector:_keyCommand]
        && ![NSWindow instancesRespondToSelector:_keyCommand];
}

// For a text control the managed side types into without an input method (a PasswordBox): learns the key's command
// from the key bindings alone, for keyEventIsUnboundCommand. Command keys get none, as the input context gives them
// none: they are the menu's.
- (void)interpretKeyBindings:(NSEvent *)event {
    _keyCommand = NULL;
    if (event.modifierFlags & NSEventModifierFlagCommand) {
        return;
    }
    _interpretingKeyBindings = YES;
    @try {
        [self interpretKeyEvents:@[event]];
    } @finally {
        // Left set, inputContext would stay nil and the window's text inputs would lose their input method.
        _interpretingKeyBindings = NO;
    }
}

// AppKit's answer to a key nobody handled: up the responder chain to the window, which plays the error sound.
- (void)keyDownNotHandled:(NSEvent *)event {
    [super keyDown:event];
}

#pragma mark - NSDraggingDestination

- (NSDragOperation)draggingEntered:(id<NSDraggingInfo>)sender {
    return uno_drag_drop_handle_entered(self, sender);
}

- (NSDragOperation)draggingUpdated:(id<NSDraggingInfo>)sender {
    return uno_drag_drop_handle_updated(self, sender);
}

- (void)draggingExited:(nullable id<NSDraggingInfo>)sender {
    uno_drag_drop_handle_exited(self, sender);
}

- (BOOL)performDragOperation:(id<NSDraggingInfo>)sender {
    return uno_drag_drop_handle_performed(self, sender);
}

#pragma mark - NSDraggingSource

- (NSDragOperation)draggingSession:(NSDraggingSession *)session sourceOperationMaskForDraggingContext:(NSDraggingContext)context {
    return uno_drag_source_operation_mask(self, context);
}

- (void)draggingSession:(NSDraggingSession *)session endedAtPoint:(NSPoint)screenPoint operation:(NSDragOperation)operation {
    uno_drag_source_session_ended(self, operation);
}

@end
