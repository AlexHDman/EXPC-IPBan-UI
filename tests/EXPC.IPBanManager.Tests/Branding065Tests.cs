using System.Reflection;
using System.Resources;
using System.Security.Cryptography;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xunit;

namespace EXPC.IPBanManager.Tests;

public class Branding065Tests
{
    [Theory]
    [InlineData("logo_Header_left.png",1254,1254,"E75D2FFB562E4BA33C57AE48659452D85155C0D26584C8DD2DCE5279CC763742")]
    [InlineData("logo_Footer_left_ui.png",2030,775,"5144F83A27D0104BF0FD9F6EDA4B311A74735C203E39BA06C39118A5D099B0B8")]
    public void ExactApprovedRuntimeBytesAreEmbeddedWithoutSourceDirectory(string name, int width, int height, string hash) => ThemeRegressionTests.Sta(() =>
    {
        using var resources = new ResourceReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("EXPC.IPBanManager.Tests.g.resources")!);
        var entries = resources.GetEnumerator(); byte[]? bytes = null;
        while (entries.MoveNext()) if ((string)entries.Key == "brand/" + name.ToLowerInvariant()) {
            using var memory = new MemoryStream(); ((Stream)entries.Value!).CopyTo(memory); bytes = memory.ToArray();
        }
        Assert.NotNull(bytes); Assert.Equal(hash, Convert.ToHexString(SHA256.HashData(bytes)));
        using var stream = new MemoryStream(bytes);
        var bitmap = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        Assert.Equal(width, bitmap.PixelWidth); Assert.Equal(height, bitmap.PixelHeight);
        var rgba = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[width*height*4]; rgba.CopyPixels(pixels, width*4, 0);
        foreach (int index in new[] { 3, width*4-1, (height-1)*width*4+3, pixels.Length-1 }) Assert.Equal(0, pixels[index]);
        Assert.Contains(pixels.Where((_, index) => index%4==3), a => a>0);
    });

    [Fact] public void FooterAdaptationChangesOnlyAlphaAndPreservesGold() => ThemeRegressionTests.Sta(() =>
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while(root!=null && !File.Exists(Path.Combine(root.FullName,"EXPC-IPBan.sln")))root=root.Parent;
        byte[] Read(string name, out int width, out int height) {
            using var stream=File.OpenRead(Path.Combine(root!.FullName,"assets",name));
            var source=BitmapDecoder.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames[0];
            var image=new FormatConvertedBitmap(source,PixelFormats.Bgra32,null,0); width=image.PixelWidth;height=image.PixelHeight;
            var bytes=new byte[width*height*4];image.CopyPixels(bytes,width*4,0);return bytes;
        }
        var original=Read("logo_Footer_left.png",out int w,out int h);
        var adapted=Read("logo_Footer_left_ui.png",out int aw,out int ah);
        Assert.Equal((w,h),(aw,ah)); int gold=0,transparent=0;
        for(int i=0;i<original.Length;i+=4){
            Assert.Equal(original[i],adapted[i]);Assert.Equal(original[i+1],adapted[i+1]);Assert.Equal(original[i+2],adapted[i+2]);
            if(original[i+2]-original[i]>=50 && original[i+1]-original[i]>=5 && original[i+2]>=original[i+1]){Assert.Equal(255,adapted[i+3]);gold++;}
            if(adapted[i+3]==0)transparent++;
        }
        Assert.Equal(371146,gold);Assert.Equal(1067895,transparent);
    });
}
