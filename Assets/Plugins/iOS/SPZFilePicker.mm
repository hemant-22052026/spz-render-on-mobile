#import <UIKit/UIKit.h>
#import <Foundation/Foundation.h>
#import "UnityInterface.h"
#import "UnityAppController.h"

@interface SPZDocumentPickerDelegate : NSObject <UIDocumentPickerDelegate>
@property(nonatomic, copy) NSString *unityObjectName;
@end

@implementation SPZDocumentPickerDelegate

- (void)documentPickerWasCancelled:(UIDocumentPickerViewController *)controller
{
    [self sendPath:nil displayName:nil error:nil cancelled:YES];
}

- (void)documentPicker:(UIDocumentPickerViewController *)controller
 didPickDocumentsAtURLs:(NSArray<NSURL *> *)urls
{
    NSURL *sourceURL = urls.firstObject;
    if (sourceURL == nil) {
        [self sendPath:nil displayName:nil error:@"No file was returned by the iOS file picker." cancelled:NO];
        return;
    }

    NSString *displayName = sourceURL.lastPathComponent ?: @"";
    if (![[displayName.pathExtension lowercaseString] isEqualToString:@"spz"]) {
        [self sendPath:nil displayName:displayName error:@"Choose a file whose name ends in .spz." cancelled:NO];
        return;
    }

    BOOL accessing = [sourceURL startAccessingSecurityScopedResource];
    NSString *cacheDirectory = NSSearchPathForDirectoriesInDomains(NSCachesDirectory, NSUserDomainMask, YES).firstObject;
    NSString *stagedName = [NSString stringWithFormat:@"spz-picker-%@.spz", NSUUID.UUID.UUIDString];
    NSURL *destinationURL = [NSURL fileURLWithPath:[cacheDirectory stringByAppendingPathComponent:stagedName]];
    NSError *copyError = nil;
    BOOL copied = [[NSFileManager defaultManager] copyItemAtURL:sourceURL toURL:destinationURL error:&copyError];
    if (accessing)
        [sourceURL stopAccessingSecurityScopedResource];

    if (!copied) {
        NSString *message = [NSString stringWithFormat:@"Could not read the selected file: %@", copyError.localizedDescription ?: @"Unknown file error."];
        [self sendPath:nil displayName:displayName error:message cancelled:NO];
        return;
    }

    [self sendPath:destinationURL.path displayName:displayName error:nil cancelled:NO];
}

- (void)sendPath:(NSString *)path displayName:(NSString *)displayName error:(NSString *)error cancelled:(BOOL)cancelled
{
    NSDictionary *result = @{
        @"path": path ?: @"",
        @"displayName": displayName ?: @"",
        @"error": error ?: @"",
        @"cancelled": @(cancelled)
    };
    NSError *jsonError = nil;
    NSData *jsonData = [NSJSONSerialization dataWithJSONObject:result options:0 error:&jsonError];
    if (jsonData == nil) {
        NSDictionary *fallback = @{@"path": @"", @"displayName": @"", @"error": @"Could not format the iOS file picker result.", @"cancelled": @NO};
        jsonData = [NSJSONSerialization dataWithJSONObject:fallback options:0 error:nil];
    }
    NSString *json = [[NSString alloc] initWithData:jsonData encoding:NSUTF8StringEncoding];
    UnitySendMessage(self.unityObjectName.UTF8String, "OnSpzPickerResult", json.UTF8String);
}

@end

static SPZDocumentPickerDelegate *s_spzPickerDelegate;

extern "C" void SPZOpenDocumentPicker(const char *unityObjectName)
{
    NSString *objectName = unityObjectName == nullptr ? @"" : [NSString stringWithUTF8String:unityObjectName];
    dispatch_async(dispatch_get_main_queue(), ^{
        UIViewController *presenter = UnityGetGLViewController();
        if (presenter == nil || presenter.presentedViewController != nil) {
            NSDictionary *result = @{@"path": @"", @"displayName": @"", @"error": @"The iOS file picker could not be presented.", @"cancelled": @NO};
            NSData *data = [NSJSONSerialization dataWithJSONObject:result options:0 error:nil];
            NSString *json = [[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding];
            UnitySendMessage(objectName.UTF8String, "OnSpzPickerResult", json.UTF8String);
            return;
        }

        s_spzPickerDelegate = [[SPZDocumentPickerDelegate alloc] init];
        s_spzPickerDelegate.unityObjectName = objectName;
        UIDocumentPickerViewController *picker = [[UIDocumentPickerViewController alloc] initWithDocumentTypes:@[@"public.data"] inMode:UIDocumentPickerModeImport];
        picker.delegate = s_spzPickerDelegate;
        picker.allowsMultipleSelection = NO;
        [presenter presentViewController:picker animated:YES completion:nil];
    });
}
