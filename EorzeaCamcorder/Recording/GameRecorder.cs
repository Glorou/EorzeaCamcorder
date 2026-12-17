using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;
using EorzeaCamcorder.Recording.Helpers;
using EorzeaCamcorder.Recording.Helpers.Ptrs;
using FFXIVClientStructs.FFXIV.Client.Graphics.Kernel;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;


namespace EorzeaCamcorder.Recording;

public class GameRecorder : IDisposable
{
    private IPluginLog Log => Service.Log;
    private ITextureReadbackProvider TextureReadback => Service.TextureReadbackProvider;
    private ITextureProvider TextureProvider => Service.TextureProvider;
    
    
    private readonly Configuration _config;
    private int _targetFps = 60;

    public IDalamudTextureWrap? PreviewTexture { get; private set; }
    public IDalamudTextureWrap? MaskTexture { get; private set; }
    public bool IsEngineRunning { get; private set; } = false;
    public bool IsRecording { get; private set; } = false;
    public bool IsReplayBufferRunning { get; private set; } = false;
    public string Initiator { get; private set; } = "User";

    private bool _isCapturing = false;
    private int _savingTasks = 0;
    public bool IsSaving => _savingTasks > 0;
    private int _waitingTasks = 0;
    public bool IsWaiting => _waitingTasks > 0;
    private long _lastReplaySaveTimeMs = -1000;
    
    public event Action<string>? OnRecordingError;

    private CancellationTokenSource? _cancellationTokenSource;
    private CancellationTokenSource? _replayCancellationTokenSource;
    private BlockingCollection<CapturedFrame>? _frameQueue;
    private BlockingCollection<byte[]>? _audioQueue;
    private Task? _encoderTask;

    private AudioRecorder? _audioRecorder;
    private volatile bool _audioCaptureStarted = false;

    private Stopwatch _recordingStopwatch = new();
    private long _encodedFrameCount = 0;

    private readonly BroadcastStream _broadcastStream = new();
    private RollingMemoryStream? _ringBuffer;
    private FileStream? _activeFileStream;
    
    private string? _currentRecordingFinalPath;
    private string? _currentRecordingTempPath;
    
    private List<(long TimestampMs, string Title)> _chapterMarkers = new();


    private ComPtr<ID3D11DeviceContext> ctx;
    private ComPtr<ID3D11Device> device;
    private ComPtr<ID3D11ComputeShader> CS;
    private byte[] shader =
    [
        0x44, 0x58, 0x42, 0x43, 0x70, 0x54, 0x88, 0x92, 0x7E, 0x86, 0xE7, 0x1D, 0x5C, 0x04, 0xB8, 0x4B, 
    0x96, 0xF9, 0x0F, 0x9A, 0x01, 0x00, 0x00, 0x00, 0xE0, 0x04, 0x00, 0x00, 0x05, 0x00, 0x00, 0x00, 
    0x34, 0x00, 0x00, 0x00, 0x88, 0x01, 0x00, 0x00, 0x98, 0x01, 0x00, 0x00, 0xA8, 0x01, 0x00, 0x00, 
    0x44, 0x04, 0x00, 0x00, 0x52, 0x44, 0x45, 0x46, 0x4C, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 
    0x00, 0x00, 0x00, 0x00, 0x05, 0x00, 0x00, 0x00, 0x3C, 0x00, 0x00, 0x00, 0x00, 0x05, 0x53, 0x43, 
    0x00, 0x01, 0x00, 0x00, 0x24, 0x01, 0x00, 0x00, 0x52, 0x44, 0x31, 0x31, 0x3C, 0x00, 0x00, 0x00, 
    0x18, 0x00, 0x00, 0x00, 0x20, 0x00, 0x00, 0x00, 0x28, 0x00, 0x00, 0x00, 0x24, 0x00, 0x00, 0x00, 
    0x0C, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xDC, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 
    0x05, 0x00, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x00, 
    0x01, 0x00, 0x00, 0x00, 0x0D, 0x00, 0x00, 0x00, 0xEC, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 
    0x05, 0x00, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0x01, 0x00, 0x00, 0x00, 
    0x01, 0x00, 0x00, 0x00, 0x0D, 0x00, 0x00, 0x00, 0xF8, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 
    0x05, 0x00, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0x02, 0x00, 0x00, 0x00, 
    0x01, 0x00, 0x00, 0x00, 0x0D, 0x00, 0x00, 0x00, 0x05, 0x01, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 
    0x05, 0x00, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0x03, 0x00, 0x00, 0x00, 
    0x01, 0x00, 0x00, 0x00, 0x0D, 0x00, 0x00, 0x00, 0x18, 0x01, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00, 
    0x05, 0x00, 0x00, 0x00, 0x05, 0x00, 0x00, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x00, 
    0x01, 0x00, 0x00, 0x00, 0x0D, 0x00, 0x00, 0x00, 0x76, 0x69, 0x65, 0x77, 0x70, 0x6F, 0x72, 0x74, 
    0x54, 0x65, 0x78, 0x74, 0x75, 0x72, 0x65, 0x00, 0x6D, 0x61, 0x73, 0x6B, 0x54, 0x65, 0x78, 0x74, 
    0x75, 0x72, 0x65, 0x00, 0x64, 0x65, 0x70, 0x74, 0x68, 0x54, 0x65, 0x78, 0x74, 0x75, 0x72, 0x65, 
    0x00, 0x77, 0x6F, 0x72, 0x6C, 0x64, 0x4E, 0x6F, 0x72, 0x6D, 0x61, 0x6C, 0x54, 0x65, 0x78, 0x74, 
    0x75, 0x72, 0x65, 0x00, 0x4F, 0x75, 0x74, 0x70, 0x75, 0x74, 0x41, 0x72, 0x72, 0x61, 0x79, 0x00, 
    0x4D, 0x69, 0x63, 0x72, 0x6F, 0x73, 0x6F, 0x66, 0x74, 0x20, 0x28, 0x52, 0x29, 0x20, 0x48, 0x4C, 
    0x53, 0x4C, 0x20, 0x53, 0x68, 0x61, 0x64, 0x65, 0x72, 0x20, 0x43, 0x6F, 0x6D, 0x70, 0x69, 0x6C, 
    0x65, 0x72, 0x20, 0x31, 0x30, 0x2E, 0x31, 0x00, 0x49, 0x53, 0x47, 0x4E, 0x08, 0x00, 0x00, 0x00, 
    0x00, 0x00, 0x00, 0x00, 0x08, 0x00, 0x00, 0x00, 0x4F, 0x53, 0x47, 0x4E, 0x08, 0x00, 0x00, 0x00, 
    0x00, 0x00, 0x00, 0x00, 0x08, 0x00, 0x00, 0x00, 0x53, 0x48, 0x45, 0x58, 0x94, 0x02, 0x00, 0x00, 
    0x50, 0x00, 0x05, 0x00, 0xA5, 0x00, 0x00, 0x00, 0x6A, 0x08, 0x00, 0x01, 0x58, 0x18, 0x00, 0x04, 
    0x00, 0x70, 0x10, 0x00, 0x00, 0x00, 0x00, 0x00, 0x55, 0x55, 0x00, 0x00, 0x58, 0x18, 0x00, 0x04, 
    0x00, 0x70, 0x10, 0x00, 0x01, 0x00, 0x00, 0x00, 0x55, 0x55, 0x00, 0x00, 0x58, 0x18, 0x00, 0x04, 
    0x00, 0x70, 0x10, 0x00, 0x02, 0x00, 0x00, 0x00, 0x55, 0x55, 0x00, 0x00, 0x58, 0x18, 0x00, 0x04, 
    0x00, 0x70, 0x10, 0x00, 0x03, 0x00, 0x00, 0x00, 0x55, 0x55, 0x00, 0x00, 0x9C, 0x40, 0x00, 0x04, 
    0x00, 0xE0, 0x11, 0x00, 0x00, 0x00, 0x00, 0x00, 0x55, 0x55, 0x00, 0x00, 0x5F, 0x00, 0x00, 0x02, 
    0x32, 0x00, 0x02, 0x00, 0x68, 0x00, 0x00, 0x02, 0x03, 0x00, 0x00, 0x00, 0x9B, 0x00, 0x00, 0x04, 
    0x08, 0x00, 0x00, 0x00, 0x08, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x3D, 0x10, 0x00, 0x89, 
    0xC2, 0x00, 0x00, 0x80, 0x43, 0x55, 0x15, 0x00, 0x32, 0x00, 0x10, 0x00, 0x00, 0x00, 0x00, 0x00, 
    0x01, 0x40, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46, 0x7E, 0x10, 0x00, 0x00, 0x00, 0x00, 0x00, 
    0x50, 0x00, 0x00, 0x06, 0x32, 0x00, 0x10, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46, 0x00, 0x02, 0x00, 
    0x46, 0x00, 0x10, 0x00, 0x00, 0x00, 0x00, 0x00, 0x3C, 0x00, 0x00, 0x07, 0x12, 0x00, 0x10, 0x00, 
    0x00, 0x00, 0x00, 0x00, 0x1A, 0x00, 0x10, 0x00, 0x00, 0x00, 0x00, 0x00, 0x0A, 0x00, 0x10, 0x00, 
    0x00, 0x00, 0x00, 0x00, 0x1F, 0x00, 0x04, 0x03, 0x0A, 0x00, 0x10, 0x00, 0x00, 0x00, 0x00, 0x00, 
    0x3E, 0x00, 0x00, 0x01, 0x15, 0x00, 0x00, 0x01, 0x36, 0x00, 0x00, 0x04, 0x32, 0x00, 0x10, 0x00, 
    0x00, 0x00, 0x00, 0x00, 0x46, 0x00, 0x02, 0x00, 0x36, 0x00, 0x00, 0x08, 0xC2, 0x00, 0x10, 0x00, 
    0x00, 0x00, 0x00, 0x00, 0x02, 0x40, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 
    0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x2D, 0x00, 0x00, 0x89, 0xC2, 0x00, 0x00, 0x80, 
    0x43, 0x55, 0x15, 0x00, 0xF2, 0x00, 0x10, 0x00, 0x01, 0x00, 0x00, 0x00, 0x46, 0x0F, 0x10, 0x00, 
    0x00, 0x00, 0x00, 0x00, 0x46, 0x7E, 0x10, 0x00, 0x00, 0x00, 0x00, 0x00, 0xA4, 0x00, 0x00, 0x07, 
    0xF2, 0xE0, 0x11, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46, 0x0F, 0x10, 0x00, 0x00, 0x00, 0x00, 0x00, 
    0x46, 0x0E, 0x10, 0x00, 0x01, 0x00, 0x00, 0x00, 0x2D, 0x00, 0x00, 0x89, 0xC2, 0x00, 0x00, 0x80, 
    0x43, 0x55, 0x15, 0x00, 0x12, 0x00, 0x10, 0x00, 0x01, 0x00, 0x00, 0x00, 0x46, 0x0F, 0x10, 0x00, 
    0x00, 0x00, 0x00, 0x00, 0x46, 0x7E, 0x10, 0x00, 0x02, 0x00, 0x00, 0x00, 0x2D, 0x00, 0x00, 0x89, 
    0xC2, 0x00, 0x00, 0x80, 0x43, 0x55, 0x15, 0x00, 0x22, 0x00, 0x10, 0x00, 0x01, 0x00, 0x00, 0x00, 
    0x46, 0x0F, 0x10, 0x00, 0x00, 0x00, 0x00, 0x00, 0xC6, 0x79, 0x10, 0x00, 0x01, 0x00, 0x00, 0x00, 
    0x36, 0x00, 0x00, 0x04, 0x32, 0x00, 0x10, 0x00, 0x02, 0x00, 0x00, 0x00, 0x46, 0x00, 0x02, 0x00, 
    0x36, 0x00, 0x00, 0x08, 0xC2, 0x00, 0x10, 0x00, 0x02, 0x00, 0x00, 0x00, 0x02, 0x40, 0x00, 0x00, 
    0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 
    0x36, 0x00, 0x00, 0x08, 0xC2, 0x00, 0x10, 0x00, 0x01, 0x00, 0x00, 0x00, 0x02, 0x40, 0x00, 0x00, 
    0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x80, 0x3F, 
    0xA4, 0x00, 0x00, 0x07, 0xF2, 0xE0, 0x11, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46, 0x0E, 0x10, 0x00, 
    0x02, 0x00, 0x00, 0x00, 0x46, 0x0E, 0x10, 0x00, 0x01, 0x00, 0x00, 0x00, 0x2D, 0x00, 0x00, 0x89, 
    0xC2, 0x00, 0x00, 0x80, 0x43, 0x55, 0x15, 0x00, 0x72, 0x00, 0x10, 0x00, 0x00, 0x00, 0x00, 0x00, 
    0x46, 0x0E, 0x10, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46, 0x7E, 0x10, 0x00, 0x03, 0x00, 0x00, 0x00, 
    0x36, 0x00, 0x00, 0x04, 0x32, 0x00, 0x10, 0x00, 0x01, 0x00, 0x00, 0x00, 0x46, 0x00, 0x02, 0x00, 
    0x36, 0x00, 0x00, 0x08, 0xC2, 0x00, 0x10, 0x00, 0x01, 0x00, 0x00, 0x00, 0x02, 0x40, 0x00, 0x00, 
    0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 
    0x36, 0x00, 0x00, 0x05, 0x82, 0x00, 0x10, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x40, 0x00, 0x00, 
    0x00, 0x00, 0x80, 0x3F, 0xA4, 0x00, 0x00, 0x07, 0xF2, 0xE0, 0x11, 0x00, 0x00, 0x00, 0x00, 0x00, 
    0x46, 0x0E, 0x10, 0x00, 0x01, 0x00, 0x00, 0x00, 0x46, 0x0E, 0x10, 0x00, 0x00, 0x00, 0x00, 0x00, 
    0x3E, 0x00, 0x00, 0x01, 0x53, 0x54, 0x41, 0x54, 0x94, 0x00, 0x00, 0x00, 0x16, 0x00, 0x00, 0x00, 
    0x03, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 
    0x00, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 
    0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 
    0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 
    0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x08, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 
    0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 
    0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 
    0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 
    0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x03, 0x00, 0x00, 0x00
    ];
    
    public GameRecorder(Configuration config)
    {
        _config = config;
        unsafe
        {
            var dev = (DeviceEx*)Device.Instance();
            ctx = (ComPtr<ID3D11DeviceContext>)Device.Instance()->D3D11DeviceContext;
            ctx.Attach(dev->D3D11DeviceContext);
            ctx.Get()->GetDevice(Ptr.Out(out OutComPtr<ID3D11Device> d3ddev));
            device.Attach(d3ddev.Value);
        }

    }

    private unsafe void SetupShader()
    {
        fixed (byte* blob = shader)
        {
            device.Get()->CreateComputeShader(blob, (nuint)shader.Length, null,
                                              Ptr.Out(out OutComPtr<ID3D11ComputeShader> cs));
            CS.Attach(cs.Value);
        }   
    }
    private void EnsureEngineRunning(string initiator)
    {
        if (IsEngineRunning) return;

        try
        {
            _targetFps = _config.TargetFps;
            IsEngineRunning = true;
            Initiator = initiator;

            _audioCaptureStarted = false;
            _encodedFrameCount = 0;
            _recordingStopwatch.Reset();
            _chapterMarkers.Clear();
            
            _audioRecorder = new AudioRecorder();
            _cancellationTokenSource = new CancellationTokenSource();
            
            _frameQueue = new BlockingCollection<CapturedFrame>(boundedCapacity: _targetFps * 2);
            
            _audioQueue = new BlockingCollection<byte[]>();
            
            var viewportId = ImGui.GetMainViewport().ID;
            _audioRecorder.StartToCallback(OnAudioDataReceived);
            
            _encoderTask = Task.Run(() => FFmpegMuxer.StartCaptureEngineAsync(
                _cancellationTokenSource.Token, _frameQueue, _audioQueue, 
                _audioRecorder, _broadcastStream, OnRecordingError));
            
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to start capture engine.");
            IsEngineRunning = false;
            CleanupResources();
        }
    }

    private async Task CheckEngineStop()
    {
        if (!IsRecording && !IsReplayBufferRunning && IsEngineRunning)
        {
            IsEngineRunning = false;
            _recordingStopwatch.Stop();
            _audioRecorder?.Stop();

            _frameQueue?.CompleteAdding();
            _audioQueue?.CompleteAdding();

            if (_encoderTask != null) try { await _encoderTask; } catch { }
            CleanupResources();
        }
    }
    
    public void StartRecording(string? customFilePath = null, string initiator = "User")
    {
        if (IsRecording) return;

        Directory.CreateDirectory(_config.OutputDirectory);

        _currentRecordingFinalPath = customFilePath ?? Path.Combine(_config.OutputDirectory, $"Recording_{DateTime.Now:yyyyMMdd_HHmmss}.{_config.OutputFormat}");
        _currentRecordingTempPath = _currentRecordingFinalPath + ".ts";

        _activeFileStream = new FileStream(_currentRecordingTempPath, FileMode.Create, FileAccess.Write, FileShare.Read);
        _broadcastStream.FileStream = _activeFileStream;
        
        IsRecording = true;
        Log.Information($"Started Recording to: {_currentRecordingFinalPath}");
        EnsureEngineRunning(initiator);
    }

    public async Task StopRecording()
    {
        if (!IsRecording) return;
        IsRecording = false;

        string tempPath = _currentRecordingTempPath!;
        string finalPath = _currentRecordingFinalPath!;
        string? metadataFile = null;
        if (_chapterMarkers.Count > 0)
        {
            metadataFile = finalPath + ".metadata.txt";
            await GenerateMetadataFileAsync(metadataFile, _chapterMarkers, _recordingStopwatch.ElapsedMilliseconds);
        }
        
        await CheckEngineStop();

        _broadcastStream.FileStream = null;
        if (_activeFileStream != null)
        {
            await _activeFileStream.DisposeAsync();
            _activeFileStream = null;
        }

        Interlocked.Increment(ref _savingTasks);
        _ = Task.Run(async () => {
            try { await FFmpegMuxer.RemuxFinalFormatAsync(tempPath, finalPath, true, null, metadataFile); }
            finally { Interlocked.Decrement(ref _savingTasks); }
        });
    }

    public void StartReplayBuffer(string initiator = "User")
    {
        if (IsReplayBufferRunning) return;
        // ReSharper disable once PossibleLossOfFraction
        int capacityBytes = (int)(((_config.VideoBitrateKbps + 200) * 1024L / 8L) * _config.ReplayBufferSeconds * 1.5);
        _ringBuffer = new RollingMemoryStream(capacityBytes);
        
        _replayCancellationTokenSource = new CancellationTokenSource();
        
        _broadcastStream.RingBuffer = _ringBuffer;
        IsReplayBufferRunning = true;
        
        Log.Information($"Replay Buffer ({_config.ReplayBufferSeconds}s) activated in RAM.");
        EnsureEngineRunning(initiator);
    }

    public async Task StopReplayBuffer()
    {
        if (!IsReplayBufferRunning) return;
        IsReplayBufferRunning = false;
        
        _replayCancellationTokenSource?.Cancel();
        _replayCancellationTokenSource?.Dispose();
        _replayCancellationTokenSource = null;
        
        _broadcastStream.RingBuffer = null;
        _ringBuffer = null;

        Log.Information("Replay Buffer deactivated.");
        await CheckEngineStop();
    }

    public void SaveReplayBuffer(string? customFilePath = null, ReplayEventPosition? positionOverride = null)
    {
        if (!IsReplayBufferRunning || _ringBuffer == null) return;
        long currentTime = Environment.TickCount64;
        if (IsSaving || IsWaiting || (currentTime - _lastReplaySaveTimeMs < 1000)) return;
        _lastReplaySaveTimeMs = currentTime;
        _ = SaveReplayBufferDelayed(customFilePath, positionOverride);
    }

    private async Task SaveReplayBufferDelayed(string? customFilePath, ReplayEventPosition? positionOverride)
    {
        var ringBuffer = _ringBuffer;
        var token = _replayCancellationTokenSource?.Token ?? CancellationToken.None;
        if (!IsReplayBufferRunning || ringBuffer == null) return;
    
        ReplayEventPosition targetPosition = positionOverride ?? _config.ReplayEventPosition;

        int delayMs = targetPosition switch
        {
            ReplayEventPosition.Start => _config.ReplayBufferSeconds * 1000,
            ReplayEventPosition.Middle => (_config.ReplayBufferSeconds * 1000) / 2,
            _ => 0
        };

        if (delayMs > 0)
        {
            Interlocked.Increment(ref _waitingTasks);
            try 
            { 
                await Task.Delay(delayMs, token); 
            }
            catch (TaskCanceledException) { return; }
            finally 
            {
                Interlocked.Decrement(ref _waitingTasks); 
            }
        }
        
        byte[] snapshot = ringBuffer.TakeSnapshot();

        Directory.CreateDirectory(_config.OutputDirectory);
        string finalPath = customFilePath ?? Path.Combine(_config.OutputDirectory, $"Replay_{DateTime.Now:yyyyMMdd_HHmmss}.{_config.OutputFormat}");
        string tempTsFile = finalPath + ".temp.ts";

        Interlocked.Increment(ref _savingTasks);

        _ = Task.Run(async () =>
        {
            try
            {
                await File.WriteAllBytesAsync(tempTsFile, snapshot);
                await FFmpegMuxer.RemuxFinalFormatAsync(tempTsFile, finalPath, true, _config.ReplayBufferSeconds);
            }
            finally { Interlocked.Decrement(ref _savingTasks); }
        });
    }
    
    private void OnAudioDataReceived(byte[] data, int size)
    {
        if (!IsEngineRunning || !_audioCaptureStarted || _audioQueue == null) return;
        _audioQueue.Add(data);
    }

    public void Update()
    {
        if (!IsEngineRunning || PreviewTexture == null || _frameQueue == null || _frameQueue.IsAddingCompleted || _isCapturing) return;

        if (!_recordingStopwatch.IsRunning)
        {
            CaptureFrameAsync(1);
            return;
        }

        double elapsedSeconds = _recordingStopwatch.Elapsed.TotalSeconds;
        long expectedFrames = (long)(elapsedSeconds * _targetFps);
        long framesToCapture = expectedFrames - _encodedFrameCount;

        if (framesToCapture > 0)
        {
            CaptureFrameAsync((int)framesToCapture);
        }
    }

    private unsafe async void CaptureFrameAsync(int repeatCount)
{
    var queueRef = _frameQueue;
    var textureRef = PreviewTexture;

    if (textureRef == null || queueRef == null || queueRef.IsAddingCompleted || MaskTexture == null) return;

    _isCapturing = true;

    try
    {
        var viewport = GetViewportTexture();
        var mask = RenderTargetManager.Instance()->GBuffers[3].Value;
        var worldNormal = RenderTargetManager.Instance()->GBuffers[0].Value;
        var depth = RenderTargetManager.Instance()->DepthStencil;
        var width = mask->ActualWidth;
        var height = mask->ActualHeight;
        
        ctx.SetShader(new D3D11Shader<ID3D11ComputeShader>(CS, null));
        ctx.SetSlotted<ID3D11ComputeShader, ID3D11Texture2D>(0, [viewport.Get(), (ComPtr<ID3D11Texture2D>)mask->D3D11Texture2D, (ComPtr<ID3D11Texture2D>)depth->D3D11Texture2D, (ComPtr<ID3D11Texture2D>)worldNormal->D3D11Texture2D]);
        D3D11_TEXTURE2D_DESC desc = new D3D11_TEXTURE2D_DESC()
        {
            ArraySize = 3
        };
        ID3D11Texture2D** textureOutputs = null;
        device.Get()->CreateTexture2D(&desc, null, textureOutputs);
        ctx.SetSlotted<ID3D11ComputeShader, ID3D11Texture2D>(5, [*textureOutputs]);
        ctx.Get()->Dispatch(8, 8, 1);
        var res = ctx.GetSlotted<ID3D11ComputeShader, ID3D11Texture2D>(5, 1);
        

        var frame = new CapturedFrame { Data = res, RepeatCount = repeatCount, Width = (int)width, Height = (int)height };
        
        if (!_recordingStopwatch.IsRunning)
        {
            _recordingStopwatch.Start();
        }
        
        if (!_audioCaptureStarted) _audioCaptureStarted = true;
        
        if (!queueRef.TryAdd(frame)) 
        {
        }
        else
        {
            _encodedFrameCount += repeatCount;
        }
    }
    catch (InvalidOperationException) 
    { 
        // queue closed mid-add
    }
    catch (Exception ex) 
    { 
        Log.Error($"Frame capture error: {ex.Message}"); 
    }
    finally
    {
        _isCapturing = false;
    }
}

    

    private static unsafe ComPtr<ID3D11Texture2D> GetViewportTexture()
    {

        var texture = default(ComPtr<ID3D11Texture2D>);
        
        var device = Device.Instance();
        fixed (Guid* piid = &IID.IID_ID3D11Texture2D)
        {
            ((IDXGISwapChain*)device->SwapChain->DXGISwapChain)->GetBuffer(0, piid, (void**)texture.GetAddressOf());
        }

        return texture;

    }
    
    
    
    public void RecoverOrphanedFiles()
    {
        if (!Directory.Exists(_config.OutputDirectory)) return;

        Task.Run(async () =>
        {
            string[] tsFiles = Directory.GetFiles(_config.OutputDirectory, "*.ts");
            foreach (var tsFile in tsFiles)
            {
                try
                {
                    using (File.Open(tsFile, FileMode.Open, FileAccess.Read, FileShare.None)) { }
                    string finalPath = tsFile.Substring(0, tsFile.Length - 3);

                    Log.Information($"Recovering orphaned file: {tsFile}");
                    
                    Interlocked.Increment(ref _savingTasks);
                    try 
                    { 
                        await FFmpegMuxer.RemuxFinalFormatAsync(tsFile, finalPath, true); 
                    }
                    finally 
                    { 
                        Interlocked.Decrement(ref _savingTasks); 
                    }
                }
                catch (IOException) { }
                catch (Exception ex)
                {
                    Log.Error($"Failed to recover {tsFile}: {ex.Message}");
                }
            }
        });
    }
    
    public void AddChapterMarker(string title)
    {
        if (!IsRecording || !_recordingStopwatch.IsRunning) return;
    
        _chapterMarkers.Add((_recordingStopwatch.ElapsedMilliseconds, title));
        Service.Log.Verbose($"Added chapter '{title}' at {_recordingStopwatch.ElapsedMilliseconds}ms");
    }
    
    private async Task GenerateMetadataFileAsync(string filePath, List<(long TimestampMs, string Title)> markers, long totalDurationMs)
    {
        using var writer = new StreamWriter(filePath);
        await writer.WriteLineAsync(";FFMETADATA1");
        if (markers.Count > 0 && markers[0].TimestampMs > 0) // need to write an initial marker so the first marker isnt stretched
        {
            await writer.WriteLineAsync("[CHAPTER]");
            await writer.WriteLineAsync("TIMEBASE=1/1000");
            await writer.WriteLineAsync("START=0");
            await writer.WriteLineAsync($"END={markers[0].TimestampMs}");
            await writer.WriteLineAsync("title=Recording Started");
        }
        
        for (int i = 0; i < markers.Count; i++)
        {
            long start = markers[i].TimestampMs;
            long end = (i + 1 < markers.Count) ? markers[i + 1].TimestampMs : totalDurationMs;

            await writer.WriteLineAsync("[CHAPTER]");
            await writer.WriteLineAsync("TIMEBASE=1/1000");
            await writer.WriteLineAsync($"START={start}");
            await writer.WriteLineAsync($"END={end}");
            string safeTitle = markers[i].Title.Replace("=", " ").Replace(";", " ").Replace("#", " "); //jic i add user strings for markers someday
            await writer.WriteLineAsync($"title={safeTitle}");
        }
    }
    
    private void CleanupResources()
    {
        _cancellationTokenSource?.Dispose(); _cancellationTokenSource = null;
        PreviewTexture?.Dispose(); PreviewTexture = null;
        _audioRecorder?.Dispose(); _audioRecorder = null;
        _ringBuffer = null;
        _activeFileStream?.Dispose(); _activeFileStream = null;
        _broadcastStream.RingBuffer = null;
        _broadcastStream.FileStream = null;
    }

    public void Dispose() 
    { 
        CS.Dispose();
        if (IsRecording) _ = StopRecording(); 
        if (IsReplayBufferRunning) _ = StopReplayBuffer();
    }
}
