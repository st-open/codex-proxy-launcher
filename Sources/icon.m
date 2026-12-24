#import <Cocoa/Cocoa.h>
int main(){@autoreleasepool{for(int i=16;i<=512;i*=2){if(i==64)continue;for(int j=1;j<=2;j++){
 int n=i*j;NSBitmapImageRep *b=[[NSBitmapImageRep alloc]initWithBitmapDataPlanes:NULL pixelsWide:n pixelsHigh:n bitsPerSample:8 samplesPerPixel:4 hasAlpha:YES isPlanar:NO colorSpaceName:NSDeviceRGBColorSpace bytesPerRow:0 bitsPerPixel:0];
 NSGraphicsContext.currentContext=[NSGraphicsContext graphicsContextWithBitmapImageRep:b];
 NSAffineTransform *t=[NSAffineTransform transform];[t scaleBy:n/100.];[t concat];
 NSBezierPath *p=[NSBezierPath bezierPathWithRoundedRect:NSMakeRect(8,8,84,84) xRadius:20 yRadius:20];
 [[[NSGradient alloc]initWithStartingColor:[NSColor colorWithSRGBRed:.03 green:.17 blue:.39 alpha:1] endingColor:[NSColor colorWithSRGBRed:.05 green:.57 blue:.82 alpha:1]]drawInBezierPath:p angle:70];
 p=[NSBezierPath bezierPath];p.lineWidth=7;p.lineCapStyle=NSLineCapStyleRound;p.lineJoinStyle=NSLineJoinStyleRound;
 [p moveToPoint:NSMakePoint(26,66)];[p lineToPoint:NSMakePoint(43,50)];[p lineToPoint:NSMakePoint(26,34)];[p moveToPoint:NSMakePoint(49,34)];[p lineToPoint:NSMakePoint(70,34)];[NSColor.whiteColor set];[p stroke];
 [[NSColor colorWithSRGBRed:.25 green:1 blue:.75 alpha:1]set];[[NSBezierPath bezierPathWithOvalInRect:NSMakeRect(57,54,18,18)]fill];
 [[b representationUsingType:NSBitmapImageFileTypePNG properties:@{}]writeToFile:[NSString stringWithFormat:@"work/Proxy.iconset/icon_%dx%d%@.png",i,i,j==2?@"@2x":@""] atomically:YES];
}}}}
