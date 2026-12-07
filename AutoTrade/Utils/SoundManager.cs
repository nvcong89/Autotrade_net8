using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;

namespace AutoTrade.Utils
{
    /// <summary>
    /// Quản lý âm thanh cho trading bot
    /// Hỗ trợ phát file .wav, .mp3 và beep sound
    /// </summary>
    
    public class SoundManager
    {
        // Windows API để phát beep
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool Beep(int frequency, int duration);

        public bool _enableSound;
        private string _soundsDirectory;
        private readonly Dictionary<string, string> _soundFiles;
        private readonly SemaphoreSlim _playLock;

        /// <summary>
        /// Khởi tạo Sound Manager
        /// </summary>
        /// <param name="enableSound">Bật/tắt âm thanh</param>
        /// <param name="soundsDirectory">Đường dẫn thư mục chứa file âm thanh (mặc định: ./sounds)</param>
        public SoundManager(bool enableSound = false, string? soundsDirectory = null)
        {
            _enableSound = enableSound;
            _soundFiles = new Dictionary<string, string>();
            _playLock = new SemaphoreSlim(1, 1);

            // Xác định thư mục sounds
            if (string.IsNullOrEmpty(soundsDirectory))
            {
                _soundsDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "sounds");
            }
            else
            {
                _soundsDirectory = soundsDirectory;
            }

            if (enableSound)
            {
                // Tạo thư mục sounds nếu chưa tồn tại
                if (!Directory.Exists(_soundsDirectory))
                {
                    Logger.Warning($"Thư mục sounds không tồn tại: {_soundsDirectory}");
                    Logger.Log("Đang tạo thư mục...");
                    try
                    {
                        Directory.CreateDirectory(_soundsDirectory);
                        Logger.Success($"Đã tạo thư mục: {_soundsDirectory}");
                    }
                    catch (Exception ex)
                    {
                        Logger.Error($"Không thể tạo thư mục: {ex.Message}");
                    }
                }

                Logger.Log($"[SOUND] Sounds directory: {_soundsDirectory}");
                Logger.Success("[SOUND] Sound system initialized (NAudio)");
            }
        }

        /// <summary>
        /// Đăng ký file âm thanh
        /// </summary>
        /// <param name="soundName">Tên định danh cho âm thanh</param>
        /// <param name="filepath">Tên file âm thanh (tương đối với thư mục sounds)</param>
        /// <returns>True nếu đăng ký thành công</returns>
        public bool RegisterSound(string soundName, string filepath)
        {
            try
            {
                string fullPath;

                // Kiểm tra đường dẫn tuyệt đối hay tương đối
                if (Path.IsPathRooted(filepath))
                {
                    fullPath = filepath;
                }
                else
                {
                    fullPath = Path.Combine(_soundsDirectory, filepath);
                }

                if (!File.Exists(fullPath))
                {
                    Logger.Warning($"[SOUND] File âm thanh không tồn tại: {fullPath}");
                    return false;
                }

                _soundFiles[soundName] = fullPath;
                Logger.Success($"[SOUND] Registered sound: {soundName} -> {filepath}");
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error($"[SOUND] Failed to register sound {soundName}: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Đăng ký nhiều file âm thanh cùng lúc
        /// </summary>
        /// <param name="soundDict">Dictionary với key là tên âm thanh, value là tên file</param>
        /// <returns>Dictionary với kết quả đăng ký</returns>
        public Dictionary<string, bool> RegisterSoundsBatch(Dictionary<string, string> soundDict)
        {
            var results = new Dictionary<string, bool>();
            foreach (var kvp in soundDict)
            {
                results[kvp.Key] = RegisterSound(kvp.Key, kvp.Value);
            }
            return results;
        }

        /// <summary>
        /// Phát âm thanh beep với tần số và thời gian xác định
        /// </summary>
        /// <param name="frequency">Tần số âm thanh (Hz) - từ 37 đến 32767</param>
        /// <param name="duration">Thời gian phát âm thanh (ms)</param>
        public void PlayBeep(int frequency, int duration)
        {
            if (!_enableSound)
                return;

            try
            {
                // Giới hạn frequency trong khoảng hợp lệ
                frequency = Math.Max(37, Math.Min(32767, frequency));

                // Phát âm thanh trong thread riêng để không chặn
                Task.Run(() =>
                {
                    try
                    {
                        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                        {
                            Beep(frequency, duration);
                        }
                        else
                        {
                            // Fallback cho Linux/Mac
                            Console.Beep(frequency, duration);
                        }
                    }
                    catch (Exception ex)
                    {
                        Logger.Warning($"[SOUND] Không thể phát beep: {ex.Message}");
                    }
                });
            }
            catch (Exception ex)
            {
                Logger.Warning($"[SOUND] Lỗi khi phát beep: {ex.Message}");
            }
        }

        /// <summary>
        /// Phát file âm thanh đã đăng ký
        /// </summary>
        /// <param name="soundName">Tên âm thanh đã đăng ký</param>
        /// <returns>True nếu phát thành công</returns>
        public bool PlaySound(string soundName)
        {
            if (!_enableSound)
                return false;

            if (!_soundFiles.ContainsKey(soundName))
            {
                Logger.Warning($"[SOUND] Sound not registered: {soundName}");
                return false;
            }

            string filepath = _soundFiles[soundName];
            return PlaySoundFile(filepath);
        }

        /// <summary>
        /// Phát file âm thanh đã đăng ký (async)
        /// </summary>
        public async Task<bool> PlaySoundAsync(string soundName)
        {
            if (!_enableSound)
                return false;

            if (!_soundFiles.ContainsKey(soundName))
            {
                Logger.Warning($"[SOUND] Sound not registered: {soundName}");
                return false;
            }

            string filepath = _soundFiles[soundName];
            return await PlaySoundFileAsync(filepath);
        }

        /// <summary>
        /// Phát file âm thanh trực tiếp (không cần đăng ký trước)
        /// Hỗ trợ .wav, .mp3
        /// </summary>
        /// <param name="filepath">Đường dẫn đến file âm thanh</param>
        /// <returns>True nếu phát thành công</returns>
        public bool PlaySoundFile(string filepath)
        {
            if (!_enableSound)
                return false;

            try
            {
                // Xử lý đường dẫn
                if (!Path.IsPathRooted(filepath))
                {
                    filepath = Path.Combine(_soundsDirectory, filepath);
                }

                if (!File.Exists(filepath))
                {
                    Logger.Warning($"[SOUND] File âm thanh không tồn tại: {filepath}");
                    return false;
                }

                // Phát trong thread riêng (non-blocking)
                Task.Run(() =>
                {
                    try
                    {
                        using var audioFile = new AudioFileReader(filepath);
                        using var outputDevice = new WaveOutEvent();

                        outputDevice.Init(audioFile);
                        outputDevice.Play();

                        // Chờ phát xong
                        while (outputDevice.PlaybackState == PlaybackState.Playing)
                        {
                            Thread.Sleep(100);
                        }
                    }
                    catch (Exception ex)
                    {
                        Logger.Warning($"[SOUND] Lỗi khi phát âm thanh: {ex.Message}");
                    }
                });

                return true;
            }
            catch (Exception ex)
            {
                Logger.Warning($"[SOUND] Lỗi khi phát âm thanh: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Phát file âm thanh trực tiếp (async, blocking)
        /// </summary>
        public async Task<bool> PlaySoundFileAsync(string filepath)
        {
            if (!_enableSound)
                return false;

            await _playLock.WaitAsync();
            try
            {
                // Xử lý đường dẫn
                if (!Path.IsPathRooted(filepath))
                {
                    filepath = Path.Combine(_soundsDirectory, filepath);
                }

                if (!File.Exists(filepath))
                {
                    Logger.Warning($"[SOUND] File âm thanh không tồn tại: {filepath}");
                    return false;
                }

                await Task.Run(() =>
                {
                    try
                    {
                        using var audioFile = new AudioFileReader(filepath);
                        using var outputDevice = new WaveOutEvent();

                        outputDevice.Init(audioFile);
                        outputDevice.Play();

                        // Chờ phát xong
                        while (outputDevice.PlaybackState == PlaybackState.Playing)
                        {
                            Thread.Sleep(100);
                        }
                    }
                    catch (Exception ex)
                    {
                        Logger.Warning($"[SOUND] Lỗi khi phát âm thanh: {ex.Message}");
                    }
                });

                return true;
            }
            catch (Exception ex)
            {
                Logger.Warning($"[SOUND] Lỗi khi phát âm thanh: {ex.Message}");
                return false;
            }
            finally
            {
                _playLock.Release();
            }
        }

        /// <summary>
        /// Lấy đường dẫn thư mục sounds hiện tại
        /// </summary>
        public string GetSoundsDirectory()
        {
            return Path.GetFullPath(_soundsDirectory);
        }

        /// <summary>
        /// Thay đổi thư mục chứa file âm thanh
        /// </summary>
        public void SetSoundsDirectory(string soundsDirectory)
        {
            _soundsDirectory = soundsDirectory;
            Logger.Log($"[SOUND] Sounds directory changed to: {_soundsDirectory}");
        }

        /// <summary>
        /// Liệt kê tất cả các âm thanh đã đăng ký
        /// </summary>
        public List<string> ListRegisteredSounds()
        {
            return _soundFiles.Keys.ToList();
        }

        /// <summary>
        /// Hủy đăng ký một âm thanh
        /// </summary>
        public bool UnregisterSound(string soundName)
        {
            if (_soundFiles.ContainsKey(soundName))
            {
                _soundFiles.Remove(soundName);
                Logger.Success($"[SOUND] Unregistered sound: {soundName}");
                return true;
            }
            else
            {
                Logger.Warning($"[SOUND] Sound not found: {soundName}");
                return false;
            }
        }

        /// <summary>
        /// Xóa tất cả các âm thanh đã đăng ký
        /// </summary>
        public void ClearAllSounds()
        {
            _soundFiles.Clear();
            Logger.Success("[SOUND] Cleared all registered sounds");
        }

        /// <summary>
        /// Bật âm thanh
        /// </summary>
        public void Enable()
        {
            _enableSound = true;
            Logger.Log("[SOUND] Sound enabled");
        }

        /// <summary>
        /// Tắt âm thanh
        /// </summary>
        public void Disable()
        {
            _enableSound = false;
            Logger.Log("[SOUND] Sound disabled");
        }

        /// <summary>
        /// Kiểm tra trạng thái âm thanh
        /// </summary>
        public bool IsEnabled()
        {
            return _enableSound;
        }

        /// <summary>
        /// Phát âm thanh cảnh báo mặc định
        /// </summary>
        public void PlayAlert()
        {
            PlayBeep(1000, 500);
        }

        /// <summary>
        /// Phát âm thanh lỗi mặc định
        /// </summary>
        public void PlayError()
        {
            PlayBeep(500, 300);
            Thread.Sleep(100);
            PlayBeep(500, 300);
        }

        /// <summary>
        /// Phát âm thanh thành công mặc định
        /// </summary>
        public void PlaySuccess()
        {
            PlayBeep(800, 200);
            Thread.Sleep(100);
            PlayBeep(1000, 200);
        }
    }

    /// <summary>
    /// Extension methods cho SoundManager
    /// </summary>
    public static class SoundManagerExtensions
    {
        /// <summary>
        /// Tạo SoundManager với cấu hình mặc định
        /// </summary>
        public static SoundManager CreateSoundManager(bool enableSound = true, string? soundsDirectory = null)
        {
            return new SoundManager(enableSound, soundsDirectory);
        }
    }
}
