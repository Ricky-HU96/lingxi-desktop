using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace LingxiDesk
{
    internal static class OcrService
    {
        internal const string Filter = "*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff;*.gif;*.webp";
        const int MaxBytes = 32 * 1024 * 1024;
        // 同一时刻只解码一张图。多张卡片排队时，可以分别取消。
        static readonly SemaphoreSlim Slots = new SemaphoreSlim(1);

        internal static bool Supported(string path)
        {
            if (String.IsNullOrWhiteSpace(path) || path.Length<4 || path[1]!=':' ||
                (path[2]!='\\' && path[2]!='/') || path.IndexOfAny(Path.GetInvalidPathChars())>=0) return false;
            return Filter.Split(';').Contains("*"+Path.GetExtension(path),StringComparer.OrdinalIgnoreCase);
        }

        internal static string[] Languages()
        {
            return OcrEngine.AvailableRecognizerLanguages.Select(l=>l.LanguageTag).ToArray();
        }

        // 系统自带的编译器使用分拆的运行时元数据，显式桥接异步结果和取消请求。
        static async Task<T> Wait<T>(IAsyncOperation<T> operation,CancellationToken token)
        {
            var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            operation.Completed = delegate(IAsyncOperation<T> result,AsyncStatus status) {
                try
                {
                    if (status==AsyncStatus.Canceled) completion.TrySetCanceled();
                    else completion.TrySetResult(result.GetResults());
                }
                catch (Exception ex) { completion.TrySetException(ex); }
            };
            using (token.Register(delegate {
                try { operation.Cancel(); }
                catch (Exception) { /* 已经完成的系统请求可能拒绝取消。 */ }
            }))
            {
                try { return await completion.Task.ConfigureAwait(false); }
                finally { operation.Close(); }
            }
        }

        static async Task<SoftwareBitmap> Decode(string path,CancellationToken token)
        {
            if (new DriveInfo(path.Substring(0,3)).DriveType == DriveType.Network)
                throw new InvalidDataException("请先将图片保存到本机。");
            using (var memory=new InMemoryRandomAccessStream())
            {
                using (var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
                using (var writer=new DataWriter(memory))
                {
                    if (file.Length==0 || file.Length>MaxBytes) throw new InvalidDataException("请选择非空且不超过 32 兆的图片。");
                    byte[] bytes=new byte[file.Length];
                    int offset=0;
                    while (offset<bytes.Length)
                    {
                        token.ThrowIfCancellationRequested();
                        int read=file.Read(bytes,offset,Math.Min(65536,bytes.Length-offset));
                        if (read==0) throw new EndOfStreamException();
                        offset+=read;
                    }
                    writer.WriteBytes(bytes);
                    await Wait(writer.StoreAsync(),token).ConfigureAwait(false);
                    writer.DetachStream();
                }
                memory.Seek(0);
                var decoder=await Wait(BitmapDecoder.CreateAsync(memory),token).ConfigureAwait(false);
                double longest=Math.Max(decoder.PixelWidth,decoder.PixelHeight);
                if (decoder.PixelWidth==0 || decoder.PixelHeight==0 || (long)decoder.PixelWidth*decoder.PixelHeight>120000000L)
                    throw new InvalidDataException("图片尺寸异常，请裁剪后重试。");
                double limit=Math.Min(3200,OcrEngine.MaxImageDimension);
                double ratio=longest>limit ? limit/longest : Math.Min(2,Math.Max(1,900/longest));
                uint width=(uint)Math.Max(1,Math.Round(decoder.PixelWidth*ratio));
                uint height=(uint)Math.Max(1,Math.Round(decoder.PixelHeight*ratio));
                var transform=new BitmapTransform { ScaledWidth=width, ScaledHeight=height, InterpolationMode=BitmapInterpolationMode.Fant };
                var provider=await Wait(decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8,
                    BitmapAlphaMode.Premultiplied,transform,ExifOrientationMode.RespectExifOrientation,
                    ColorManagementMode.DoNotColorManage),token).ConfigureAwait(false);
                var data=provider.DetachPixelData();
                if (decoder.OrientedPixelWidth!=decoder.PixelWidth) { uint swap=height; height=width; width=swap; }
                if (data.Length!=width*height*4) throw new InvalidDataException("无法读取图片像素。");
                // 将透明截图放在白底上，以免透明背景中的黑字被误读为整片黑色。
                for (int i=0;i<data.Length;i+=4)
                {
                    if ((i & 65535)==0) token.ThrowIfCancellationRequested();
                    int white=255-data[i+3];
                    if (white==0) continue;
                    for (int j=i;j<i+3;j++) data[j]=(byte)Math.Min(255,data[j]+white);
                    data[i+3]=255;
                }
                using (var buffer=new DataWriter())
                {
                    buffer.WriteBytes(data);
                    return SoftwareBitmap.CreateCopyFromBuffer(buffer.DetachBuffer(),BitmapPixelFormat.Bgra8,
                        (int)width,(int)height,BitmapAlphaMode.Ignore);
                }
            }
        }

        static async Task<string> Recognize(string path,string language,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var selected=OcrEngine.AvailableRecognizerLanguages.FirstOrDefault(l=>l.LanguageTag==language);
            var engine=String.IsNullOrEmpty(language) ? OcrEngine.TryCreateFromUserProfileLanguages() :
                selected==null ? null : OcrEngine.TryCreateFromLanguage(selected);
            if (engine==null && String.IsNullOrEmpty(language))
            {
                var first=OcrEngine.AvailableRecognizerLanguages.FirstOrDefault();
                if (first!=null) engine=OcrEngine.TryCreateFromLanguage(first);
            }
            if (engine==null) throw new NotSupportedException("缺少识别语言，请在系统语言设置中添加文字识别功能。");
            using (var bitmap=await Decode(path,token).ConfigureAwait(false))
            {
                token.ThrowIfCancellationRequested();
                var result=await Wait(engine.RecognizeAsync(bitmap),token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return OcrText.Display(String.Join("\n",result.Lines.Select(line=>line.Text)));
            }
        }

        internal static async Task<string> ReadAsync(string path,string language,CancellationToken token)
        {
            if (!Supported(path)) throw new InvalidDataException("请选择一张本机图片。");
            await Slots.WaitAsync(token).ConfigureAwait(false);
            try
            {
                return await Task.Run(()=>Recognize(path,language,token),token).ConfigureAwait(false);
            }
            finally { Slots.Release(); }
        }
    }
}
