using ShredSaber.Util;

namespace ShredSaber.AppLogic {
	// Requeue-history bookkeeping: keeps the last N played level ids so the picker doesn't
	// immediately repeat a song. (The upstream request-queue this grew out of was removed
	// with the chat-request feature - the history half is still core selection behavior.)
	class SongQueue {
		static RollingList<string> _requeueBlockList;

		public RollingList<string> requeueBlockList => _requeueBlockList;

		public SongQueue() {
			if(_requeueBlockList == null) {
				_requeueBlockList = new RollingList<string>(Config.Instance.queue_requeueLimit, true);
			} else {
				SetRequeueBlockListSize(Config.Instance.queue_requeueLimit);
			}
		}

		public void SetRequeueBlockListSize(int size) {
			requeueBlockList.SetSize(size);
		}

		public void Clear() {
			_requeueBlockList?.Clear();
		}

		public bool IsInHistory(string levelId) => _requeueBlockList.Contains(MapUtil.GetLevelIdWithoutUniquenessAddition(levelId)) == true;
		public void AddToHistory(string levelId) => _requeueBlockList.Add(MapUtil.GetLevelIdWithoutUniquenessAddition(levelId));
	}
}