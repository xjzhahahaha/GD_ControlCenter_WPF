using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using GD_ControlCenter_WPF.Models;
using GD_ControlCenter_WPF.Models.Messages;
using GD_ControlCenter_WPF.Models.Messages.GD_ControlCenter_WPF.Models.Messages;
using GD_ControlCenter_WPF.Services;
using GD_ControlCenter_WPF.Services.Spectrometer;
using GD_ControlCenter_WPF.Services.Spectrometer.Logic;
using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace GD_ControlCenter_WPF.ViewModels
{
    // 类名改为 SpatialDistributionViewModel
    public partial class SpatialDistributionViewModel : ObservableObject, IDisposable
    {
        private readonly GeneralDeviceService _generalDeviceService;
        private readonly HighVoltageService _highVoltageService;
        private readonly ISpectrometerService _spectrometerService;
        private readonly SpectrometerLogic _spectralLogic;
        private readonly JsonConfigService _configService;

        private CancellationTokenSource? _cts;
        private readonly Stopwatch _stopwatch = new Stopwatch();

        // 变量名调整 _isInjecting -> _isScanning
        private bool _isScanning = false;
        private double _currentBackgroundIntensity = 0;
        private double _currentPeakInCycle = 0;
        private bool _isRecordingPeak = false;

        [ObservableProperty] private string _targetElementName = "Pb";
        [ObservableProperty] private double _targetWavelength = 405.78;

        // 集合改名为 SpatialResults
        public ObservableCollection<SpatialResultModel> SpatialResults { get; } = new();

        // 构造函数改名
        public SpatialDistributionViewModel(
            GeneralDeviceService generalDeviceService,
            HighVoltageService highVoltageService,
            ISpectrometerService spectrometerService,
            SpectrometerLogic spectralLogic,
            JsonConfigService configService)
        {
            _generalDeviceService = generalDeviceService;
            _highVoltageService = highVoltageService;
            _spectrometerService = spectrometerService;
            _spectralLogic = spectralLogic;
            _configService = configService;

            WeakReferenceMessenger.Default.Register<SpectralDataMessage>(this, OnSpectralDataReceived);
        }

        public SpatialDistributionViewModel()
        {
        }

        [RelayCommand]
        private async Task CollectBackgroundAsync()
        {
            try
            {
                var data = await _spectrometerService.MeasureOnceAsync();
                if (data != null)
                {
                    _currentBackgroundIntensity = _spectralLogic.GetIntensityAtWavelength(data, _targetWavelength);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"背景采集失败: {ex.Message}");
            }
        }

        // 命令名称改名 StartScanningAsync
        [RelayCommand]
        private async Task StartScanningAsync()
        {
            if (_isScanning) return;
            _isScanning = true;
            _cts = new CancellationTokenSource();

            Application.Current.Dispatcher.Invoke(() => SpatialResults.Clear());
            _stopwatch.Restart();

            try
            {
                var config = _configService.Load();

                _highVoltageService.SetHighVoltage(config.LastHvVoltage, config.LastHvCurrent);
                _generalDeviceService.ControlPeristalticPump((short)config.LastPumpSpeed, config.IsPumpClockwise, isStart: true);
                _spectrometerService.StartContinuousMeasurement();

                await Task.Delay(3000, _cts.Token);

                for (int i = 1; i <= 3; i++)
                {
                    _generalDeviceService.ControlSteeringValve(true);
                    double startTime = _stopwatch.Elapsed.TotalSeconds;
                    _currentPeakInCycle = 0;
                    _isRecordingPeak = true;

                    await Task.Delay(5000, _cts.Token);

                    _generalDeviceService.ControlSteeringValve(false);

                    await Task.Delay(10000, _cts.Token);

                    _isRecordingPeak = false;
                    double endTime = _stopwatch.Elapsed.TotalSeconds;

                    Application.Current.Dispatcher.Invoke(() =>
                    {
                        SpatialResults.Add(new SpatialResultModel // 替换为新的 Model
                        {
                            ElementName = _targetElementName,
                            ScanIndex = i, // 替换为 ScanIndex
                            BackgroundIntensity = _currentBackgroundIntensity,
                            PeakIntensity = _currentPeakInCycle,
                            StartTime = startTime,
                            EndTime = endTime
                        });
                    });
                }
            }
            catch (TaskCanceledException) { }
            finally
            {
                StopHardware();
                _isScanning = false;
            }
        }

        [RelayCommand]
        private void StopScanning()
        {
            _cts?.Cancel();
            StopHardware();
        }

        private void StopHardware()
        {
            _highVoltageService.SetHighVoltage(0, 0);
            _generalDeviceService.ControlPeristalticPump(0, true, false);
            _generalDeviceService.ControlSteeringValve(false);
            _spectrometerService.StopMeasurement();
            _stopwatch.Stop();
        }

        private void OnSpectralDataReceived(object recipient, SpectralDataMessage message)
        {
            if (!_isScanning) return;
            double currentIntensity = _spectralLogic.GetIntensityAtWavelength(message.Value, _targetWavelength);
            if (_isRecordingPeak && currentIntensity > _currentPeakInCycle)
            {
                _currentPeakInCycle = currentIntensity;
            }

            // 替换为发送新的消息 SpatialDistributionPlotMessage
            WeakReferenceMessenger.Default.Send(new SpatialDistributionPlotMessage(new PlotPoint(_stopwatch.Elapsed.TotalSeconds, currentIntensity)));
        }

        public void Dispose()
        {
            WeakReferenceMessenger.Default.UnregisterAll(this);
            StopHardware();
        }
    }
}