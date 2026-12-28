using System.Threading.Tasks;
using SongDetailsCache;

namespace ShredSaber.Util {
	static class SongDetailsUtil {
		public static SongDetails instance = null;

		public static async Task<SongDetails> Init() => instance ??= await SongDetails.Init();
	}
}
