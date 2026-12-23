using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using JoyDesk.Models;
using Application = System.Windows.Application;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Point = System.Windows.Point;

namespace JoyDesk.UI.Controls;

/// <summary>
/// Pure native WPF Viewport3D controller showcase stage (zero third-party NuGet dependencies).
/// Loads calibrated JMSH v2 binary meshes (Switch Pro, Dual Joy-Con, Single Joy-Con L/R) with UVs,
/// plays a spin-in scale-up entrance animation, smoothly flies the camera to any pressed/clicked button,
/// animates live 3D button depression/emissive glow + analog stick tilt, and switches skins instantaneously.
/// </summary>
public sealed class Controller3DStage : Grid
{
    public sealed record JMeshPart(
        string Name,
        string Role,
        Point3D Centroid,
        Point3DCollection Positions,
        Vector3DCollection Normals,
        PointCollection Uvs,
        Int32Collection Indices);

    private sealed class PartInstance
    {
        public required string Name { get; init; }
        public required string Role { get; init; }
        public required string? ButtonKey { get; init; }
        public required string[] AssociatedKeys { get; init; }
        public required GeometryModel3D Model { get; init; }
        public required DiffuseMaterial Diffuse { get; init; }
        public required EmissiveMaterial Emissive { get; init; }
        public required TranslateTransform3D PressOffset { get; init; }
        public required Point3D Centroid { get; init; }
    }

    private static readonly Dictionary<string, List<JMeshPart>> MeshCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, BitmapImage> TextureCache = new(StringComparer.OrdinalIgnoreCase);

    private readonly Viewport3D _viewport;
    private readonly PerspectiveCamera _camera;
    private readonly ModelVisual3D _sceneVisual;
    private readonly Model3DGroup _sceneRoot;
    private readonly Model3DGroup _controllerGroup;

    // Hero entrance & hover transforms on controller root
    private readonly ScaleTransform3D _entranceScale = new(1, 1, 1);
    private readonly AxisAngleRotation3D _entranceSpinY = new(new Vector3D(0, 1, 0), 0);
    private readonly TranslateTransform3D _hoverOffset = new(0, 0, 0);

    // Live analog stick tilt transforms
    private readonly AxisAngleRotation3D _leftStickTiltX = new(new Vector3D(1, 0, 0), 0);
    private readonly AxisAngleRotation3D _leftStickTiltY = new(new Vector3D(0, 1, 0), 0);
    private readonly AxisAngleRotation3D _rightStickTiltX = new(new Vector3D(1, 0, 0), 0);
    private readonly AxisAngleRotation3D _rightStickTiltY = new(new Vector3D(0, 1, 0), 0);

    private readonly List<PartInstance> _activeParts = [];
    private readonly Dictionary<GeometryModel3D, PartInstance> _hitTestParts = [];
    private readonly Dictionary<string, List<PartInstance>> _buttonParts = new(StringComparer.OrdinalIgnoreCase);

    // Camera orbit / pan / focus state (smoothly damped every frame)
    private double _camYaw = 0, _targetYaw = 0;
    private double _camPitch = 7, _targetPitch = 7;
    private double _camDist = 5.45, _targetDist = 5.45;
    private double _lookX = 0, _targetLookX = 0;
    private double _lookY = -0.04, _targetLookY = -0.04;
    private double _lookZ = 0, _targetLookZ = 0;
    private bool _isHeroFramed = true;

    // Entrance animation state
    private bool _entrancePlaying;
    private double _entranceElapsed;
    private const double EntranceDurationSec = 0.98;

    private string _currentMode = "Pro";
    private ControllerSkinDefinition _currentSkin = ControllerSkinCatalog.Skins[0];
    private string? _selectedButton;
    private readonly List<string> _multiSelectedButtons = [];
    private HashSet<string> _pressedButtons = new(StringComparer.OrdinalIgnoreCase);
    private bool _animActive = true;
    private bool _loopAttached;
    private long _lastTickMs;
    private long _lastIdleHoverMs;
    private int _lastLedScanPhase = -1;
    private double _hoverPhase;

    // Live hardware indicator LEDs (top charging LED + bottom P1~P4 Bluetooth/player LEDs)
    private EmissiveMaterial? _chargeLedEmissive;
    private readonly EmissiveMaterial?[] _playerLedEmissives = new EmissiveMaterial?[4];
    private bool _ledConnected;
    private bool _ledCharging;
    private bool _ledBluetooth;

    // Mouse orbit (left-drag) & pan (right-drag) interaction
    private bool _isDragging;
    private bool _isPanning;
    private Point _dragOrigin;
    private Point _dragStart;
    private bool _dragMoved;

    public event Action<string>? ButtonClicked;
    public event Action<IReadOnlyList<string>>? MultiSelectionChanged;
    public event Action<int>? MultiSelectionLimitReached;
    public event Action? EmptySpaceClicked;
    public event Action? ViewResetRequested;

    public string CurrentMode => _currentMode;
    public string CurrentSkinId => _currentSkin.Id;
    public IReadOnlyList<string> MultiSelectedButtons => _multiSelectedButtons;

    public Controller3DStage()
    {
        Background = Brushes.Transparent;
        ClipToBounds = true;

        _camera = new PerspectiveCamera
        {
            Position = new Point3D(0, 0.55, 5.45),
            LookDirection = new Vector3D(0, -0.55, -5.45),
            UpDirection = new Vector3D(0, 1, 0),
            FieldOfView = 36,
            NearPlaneDistance = 0.1,
            FarPlaneDistance = 40
        };

        _sceneRoot = new Model3DGroup();
        _controllerGroup = new Model3DGroup();
        var rootTx = new Transform3DGroup();
        rootTx.Children.Add(_entranceScale);
        rootTx.Children.Add(new RotateTransform3D(_entranceSpinY));
        rootTx.Children.Add(_hoverOffset);
        _controllerGroup.Transform = rootTx;

        // Tuned studio 3-point + rim lighting calibrated for bright light background:
        // keeps dark charcoal / obsidian shells DEEP & rich (never washed-out pale!)
        _sceneRoot.Children.Add(new AmbientLight(Color.FromRgb(0x46, 0x4C, 0x58)));
        _sceneRoot.Children.Add(new DirectionalLight(Color.FromRgb(0xEB, 0xEE, 0xF5), new Vector3D(-0.45, -0.72, -0.82))); // Overhead key
        _sceneRoot.Children.Add(new DirectionalLight(Color.FromRgb(0xA4, 0xB8, 0xD2), new Vector3D(0.75, -0.25, -0.60)));  // Cool right fill
        _sceneRoot.Children.Add(new DirectionalLight(Color.FromRgb(0xC2, 0xCE, 0xE0), new Vector3D(0.10, 0.65, 0.78)));    // Back rim kicker
        _sceneRoot.Children.Add(_controllerGroup);

        _sceneVisual = new ModelVisual3D { Content = _sceneRoot };
        _viewport = new Viewport3D
        {
            Camera = _camera,
            ClipToBounds = true
        };
        _viewport.Children.Add(_sceneVisual);
        Children.Add(_viewport);

        MouseLeftButtonDown += OnMouseDown;
        MouseRightButtonDown += OnRightMouseDown;
        MouseMove += OnMouseMove;
        MouseLeftButtonUp += OnMouseUp;
        MouseRightButtonUp += OnRightMouseUp;
        LostMouseCapture += (_, _) => { _isDragging = false; _isPanning = false; Cursor = null; };
        MouseWheel += OnMouseWheel;
        SizeChanged += (_, _) => OnStageSizeChanged();
        Loaded += (_, _) =>
        {
            if (_isHeroFramed)
            {
                _targetDist = ComputeHeroDistance(_currentMode);
                if (!_entrancePlaying) _camDist = _targetDist;
                UpdateCameraTransform();
            }
            AttachFrameLoop(true);
        };
        Unloaded += (_, _) => AttachFrameLoop(false);

        RebuildModel("Pro", _currentSkin, playEntrance: false);
    }

    public static List<JMeshPart> LoadJMesh(string resourceFileName)
    {
        if (MeshCache.TryGetValue(resourceFileName, out var cached))
            return cached;

        using var stream = OpenModelStream(resourceFileName);
        if (stream is null)
            return [];

        var parts = ParseJMeshStream(stream);
        MeshCache[resourceFileName] = parts;
        return parts;
    }

    public static List<JMeshPart> ParseJMeshStream(Stream stream)
    {
        var parts = new List<JMeshPart>();
        using var br = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        byte[] magic = br.ReadBytes(4);
        if (magic.Length < 4 || magic[0] != 'J' || magic[1] != 'M' || magic[2] != 'S' || magic[3] != 'H')
            throw new InvalidDataException("Invalid JMSH header.");

        uint version = br.ReadUInt32();
        uint partCount = br.ReadUInt32();
        for (int p = 0; p < partCount; p++)
        {
            ushort nlen = br.ReadUInt16();
            string name = Encoding.UTF8.GetString(br.ReadBytes(nlen));
            ushort rlen = br.ReadUInt16();
            string role = Encoding.UTF8.GetString(br.ReadBytes(rlen));
            var centroid = new Point3D(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());

            uint vcount = br.ReadUInt32();
            var positions = new Point3DCollection((int)vcount);
            for (int i = 0; i < vcount; i++)
                positions.Add(new Point3D(br.ReadSingle(), br.ReadSingle(), br.ReadSingle()));

            var normals = new Vector3DCollection((int)vcount);
            for (int i = 0; i < vcount; i++)
                normals.Add(new Vector3D(br.ReadSingle(), br.ReadSingle(), br.ReadSingle()));

            var uvs = new PointCollection((int)vcount);
            if (version >= 2)
            {
                for (int i = 0; i < vcount; i++)
                    uvs.Add(new Point(br.ReadSingle(), br.ReadSingle()));
            }

            uint icount = br.ReadUInt32();
            var indices = new Int32Collection((int)icount);
            for (int i = 0; i < icount; i++)
                indices.Add((int)br.ReadUInt32());

            positions.Freeze();
            normals.Freeze();
            uvs.Freeze();
            indices.Freeze();

            parts.Add(new JMeshPart(name, role, centroid, positions, normals, uvs, indices));
        }
        return parts;
    }

    private static Stream? OpenModelStream(string fileName)
    {
        try
        {
            var uri = new Uri($"pack://application:,,,/JoyDesk;component/Assets/Models/{fileName}", UriKind.Absolute);
            var res = Application.GetResourceStream(uri);
            if (res?.Stream is not null)
                return res.Stream;
        }
        catch { }

        // Fallback to local Assets/Models folder (for headless tests without WPF Application pack URI)
        string baseDir = AppContext.BaseDirectory;
        string[] candidates =
        [
            Path.Combine(baseDir, "Assets", "Models", fileName),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "src", "JoyDesk", "Assets", "Models", fileName)),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "..", "src", "JoyDesk", "Assets", "Models", fileName))
        ];
        foreach (string path in candidates)
        {
            if (File.Exists(path))
                return File.OpenRead(path);
        }
        return null;
    }

    private static BitmapImage? LoadTexture(string? packUri)
    {
        if (string.IsNullOrWhiteSpace(packUri)) return null;
        if (TextureCache.TryGetValue(packUri, out var cached)) return cached;

        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(packUri, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();
            TextureCache[packUri] = bmp;
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    public void SetModeAndSkin(string mode, ControllerSkinDefinition skin, bool playEntrance = false)
    {
        bool modeChanged = !string.Equals(_currentMode, mode, StringComparison.OrdinalIgnoreCase);
        bool skinChanged = !string.Equals(_currentSkin.Id, skin.Id, StringComparison.OrdinalIgnoreCase);
        if (!modeChanged && !skinChanged && !playEntrance)
            return;

        RebuildModel(mode, skin, playEntrance);
    }

    public void PlayEntranceAnimation()
    {
        if (!SystemParameters.ClientAreaAnimation)
        {
            SnapToHeroPose();
            return;
        }
        _entrancePlaying = true;
        _entranceElapsed = 0;
        _entranceScale.ScaleX = 0.05;
        _entranceScale.ScaleY = 0.05;
        _entranceScale.ScaleZ = 0.05;
        _entranceSpinY.Angle = -240;
        ResetCameraToHero();
    }

    public double ComputeHeroDistance(string mode)
    {
        double halfTanH = Math.Tan(_camera.FieldOfView * Math.PI / 360.0);
        double vw = ActualWidth > 120 ? ActualWidth : 1240.0;
        double vh = ActualHeight > 120 ? ActualHeight : 710.0;
        double aspect = Math.Clamp(vw / vh, 0.75, 2.8);

        (double modelW, double modelH) = mode switch
        {
            "Dual" => (2.40, 1.62),
            "SingleL" or "SingleR" => (1.15, 1.62),
            _ => (2.20, 1.54)
        };

        // Keep balanced studio margins on all window sizes (approx 58% width / 65% height max)
        double distForWidth = (modelW / 0.58) / (2.0 * halfTanH);
        double distForHeight = (modelH / 0.65) * aspect / (2.0 * halfTanH);
        return Math.Clamp(Math.Max(distForWidth, distForHeight), 4.4, 8.6);
    }

    private void OnStageSizeChanged()
    {
        if (_isHeroFramed && string.IsNullOrEmpty(_selectedButton))
        {
            _targetDist = ComputeHeroDistance(_currentMode);
        }
    }

    public void SnapToHeroPose()
    {
        _entrancePlaying = false;
        _entranceScale.ScaleX = 1.0;
        _entranceScale.ScaleY = 1.0;
        _entranceScale.ScaleZ = 1.0;
        _entranceSpinY.Angle = 0;
        _hoverOffset.OffsetY = 0;
        _isHeroFramed = true;
        _camYaw = 0;
        _camPitch = 7;
        _camDist = ComputeHeroDistance(_currentMode);
        _lookX = 0;
        _lookY = -0.04;
        _lookZ = 0;
        _targetYaw = _camYaw;
        _targetPitch = _camPitch;
        _targetDist = _camDist;
        _targetLookX = _lookX;
        _targetLookY = _lookY;
        _targetLookZ = 0;
        UpdateCameraTransform();
    }

    public void ResetCameraToHero()
    {
        _isHeroFramed = true;
        _targetYaw = 0;
        _targetPitch = 7;
        _targetDist = ComputeHeroDistance(_currentMode);
        _targetLookX = 0;
        _targetLookY = -0.04;
        _targetLookZ = 0;
        ViewResetRequested?.Invoke();
    }

    public void ClearSelection(bool resetCamera = false)
    {
        bool hadMulti = _multiSelectedButtons.Count > 0;
        _selectedButton = null;
        _multiSelectedButtons.Clear();
        RefreshButtonHighlights();
        if (hadMulti)
            MultiSelectionChanged?.Invoke(Array.Empty<string>());
        if (resetCamera)
            ResetCameraToHero();
    }

    public void SetMultiSelectedButtons(IEnumerable<string> keys, bool notify = false)
    {
        _selectedButton = null;
        _multiSelectedButtons.Clear();
        foreach (var k in keys)
        {
            if (!string.IsNullOrWhiteSpace(k)
                && !_multiSelectedButtons.Contains(k, StringComparer.OrdinalIgnoreCase)
                && _multiSelectedButtons.Count < 4)
            {
                _multiSelectedButtons.Add(k);
            }
        }
        RefreshButtonHighlights();
        if (notify)
            MultiSelectionChanged?.Invoke(_multiSelectedButtons.ToList());
    }

    public void UpdateConnectionIndicators(bool isConnected, bool isCharging, bool isBluetooth)
    {
        _ledConnected = isConnected;
        _ledCharging = isCharging;
        _ledBluetooth = isBluetooth;
        RefreshIndicatorLeds();
    }

    /// <summary>
    /// Smoothly orbits and zooms the 3D camera directly onto the requested button region.
    /// </summary>
    public void FocusButton(string? buttonKey)
    {
        _selectedButton = buttonKey;
        RefreshButtonHighlights();

        if (string.IsNullOrWhiteSpace(buttonKey))
        {
            ResetCameraToHero();
            return;
        }

        _isHeroFramed = false;
        _targetLookZ = 0;
        string k = buttonKey.Trim();
        // Offset camera target slightly left so the focused button sits cleanly in the center-right area beside the left sidebar
        const double sidebarOffsetX = -0.44;
        switch (k)
        {
            case "ZL":
            case "L":
                _targetYaw = -22; _targetPitch = 36; _targetDist = 3.45; _targetLookX = -0.45 + sidebarOffsetX; _targetLookY = 0.44;
                break;
            case "ZR":
            case "R":
                _targetYaw = 24; _targetPitch = 36; _targetDist = 3.45; _targetLookX = 0.45 + sidebarOffsetX; _targetLookY = 0.44;
                break;
            case "A":
            case "B":
            case "X":
            case "Y":
                _targetYaw = 16; _targetPitch = 10; _targetDist = 3.25; _targetLookX = 0.54 + sidebarOffsetX; _targetLookY = 0.16;
                break;
            case "DpadUp":
            case "DpadDown":
            case "DpadLeft":
            case "DpadRight":
                _targetYaw = -14; _targetPitch = 4; _targetDist = 3.25; _targetLookX = -0.34 + sidebarOffsetX; _targetLookY = -0.14;
                break;
            case "LStick":
            case "LeftStick":
                _targetYaw = -18; _targetPitch = 14; _targetDist = 3.25; _targetLookX = -0.56 + sidebarOffsetX; _targetLookY = 0.20;
                break;
            case "RStick":
            case "RightStick":
                _targetYaw = 14; _targetPitch = 8; _targetDist = 3.25; _targetLookX = 0.34 + sidebarOffsetX; _targetLookY = -0.14;
                break;
            case "Plus":
            case "Minus":
            case "Home":
            case "Capture":
                _targetYaw = 0; _targetPitch = 12; _targetDist = 3.35; _targetLookX = 0.0 + sidebarOffsetX; _targetLookY = 0.20;
                break;
            default:
                ResetCameraToHero();
                break;
        }
    }

    public void UpdateLiveHardware(double lx, double ly, double rx, double ry, HashSet<string> pressedButtons)
    {
        _pressedButtons = pressedButtons;
        _leftStickTiltX.Angle = Math.Clamp(-ly * 22.0, -24, 24);
        _leftStickTiltY.Angle = Math.Clamp(lx * 22.0, -24, 24);
        _rightStickTiltX.Angle = Math.Clamp(-ry * 22.0, -24, 24);
        _rightStickTiltY.Angle = Math.Clamp(rx * 22.0, -24, 24);
        RefreshButtonHighlights();
    }

    public void SetAnimationsActive(bool active)
    {
        _animActive = active;
        AttachFrameLoop(active && IsLoaded);
    }

    private void RebuildModel(string mode, ControllerSkinDefinition skin, bool playEntrance)
    {
        bool modeChanged = !string.Equals(_currentMode, mode, StringComparison.OrdinalIgnoreCase) || _controllerGroup.Children.Count == 0;
        _currentMode = mode;
        _currentSkin = skin;
        _controllerGroup.Children.Clear();
        _activeParts.Clear();
        _hitTestParts.Clear();
        _buttonParts.Clear();
        _chargeLedEmissive = null;
        Array.Clear(_playerLedEmissives);

        if (string.Equals(mode, "Dual", StringComparison.OrdinalIgnoreCase))
        {
            AddMeshSet(LoadJMesh("joycon_l.jmesh"), skin, isJoyCon: true, isLeftJoyCon: true, offsetX: -0.60, yawDeg: 6);
            AddMeshSet(LoadJMesh("joycon_r.jmesh"), skin, isJoyCon: true, isLeftJoyCon: false, offsetX: 0.60, yawDeg: -6);
        }
        else if (string.Equals(mode, "SingleL", StringComparison.OrdinalIgnoreCase))
        {
            AddMeshSet(LoadJMesh("joycon_l.jmesh"), skin, isJoyCon: true, isLeftJoyCon: true, offsetX: 0, yawDeg: 0);
        }
        else if (string.Equals(mode, "SingleR", StringComparison.OrdinalIgnoreCase))
        {
            AddMeshSet(LoadJMesh("joycon_r.jmesh"), skin, isJoyCon: true, isLeftJoyCon: false, offsetX: 0, yawDeg: 0);
        }
        else
        {
            AddMeshSet(LoadJMesh("switch_pro.jmesh"), skin, isJoyCon: false, isLeftJoyCon: false, offsetX: 0, yawDeg: 0);
            AddSwitchProHardwareDetails(_controllerGroup);
        }

        // Only adjust camera distance when controller form-factor changed or entrance plays;
        // switching skins keeps exact current camera distance & scale with zero zoom jump!
        if (modeChanged || playEntrance)
        {
            _targetDist = ComputeHeroDistance(mode);
            if (!playEntrance && _isHeroFramed)
                _camDist = _targetDist;
        }

        RefreshButtonHighlights();
        RefreshIndicatorLeds();
        if (playEntrance)
            PlayEntranceAnimation();
        else
            UpdateCameraTransform();
    }

    private void AddSwitchProHardwareDetails(Model3DGroup root)
    {
        var details = new Model3DGroup();

        // 1. Top Sync / Reset Button (left of USB-C port, flush embedded at top edge maxY=0.740, Z=0.075)
        var bezelMat = new MaterialGroup();
        bezelMat.Children.Add(new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x18, 0x1B, 0x22))));
        bezelMat.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(90, 210, 220, 235)), 42));

        var syncBtnMat = new MaterialGroup();
        syncBtnMat.Children.Add(new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x2D, 0x33, 0x40))));
        syncBtnMat.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(130, 240, 245, 255)), 64));

        details.Children.Add(new GeometryModel3D(CreateCylinderY(-0.175, 0.733, 0.075, 0.035, 0.020, 20), bezelMat) { BackMaterial = bezelMat });
        details.Children.Add(new GeometryModel3D(CreateCylinderY(-0.175, 0.738, 0.075, 0.025, 0.018, 20), syncBtnMat) { BackMaterial = syncBtnMat });

        // 2. Top USB-C Port (centered on top edge, embedded into shell so zero gap from any angle)
        var usbRimMat = new MaterialGroup();
        usbRimMat.Children.Add(new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x47, 0x55, 0x69))));
        usbRimMat.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(160, 245, 250, 255)), 72));
        var usbInnerMat = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x0B, 0x0E, 0x14)));

        details.Children.Add(new GeometryModel3D(CreateBox(0.0, 0.734, 0.075, 0.132, 0.020, 0.050), usbRimMat) { BackMaterial = usbRimMat });
        details.Children.Add(new GeometryModel3D(CreateBox(0.0, 0.739, 0.075, 0.106, 0.014, 0.032), usbInnerMat) { BackMaterial = usbInnerMat });

        // 3. Top Charging Indicator LED (right of USB-C port, flush embedded at Z=0.075)
        _chargeLedEmissive = new EmissiveMaterial(new SolidColorBrush(Color.FromArgb(160, 0xF5, 0x9E, 0x0B)));
        var chargeLedMat = new MaterialGroup();
        chargeLedMat.Children.Add(new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x3B, 0x42, 0x52))));
        chargeLedMat.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)), 64));
        chargeLedMat.Children.Add(_chargeLedEmissive);

        details.Children.Add(new GeometryModel3D(CreateCylinderY(0.118, 0.733, 0.075, 0.022, 0.018, 16), bezelMat) { BackMaterial = bezelMat });
        details.Children.Add(new GeometryModel3D(CreateCylinderY(0.118, 0.738, 0.075, 0.015, 0.014, 16), chargeLedMat) { BackMaterial = chargeLedMat });

        // 4. Bottom 4 Bluetooth / Player Indicator LEDs (recessed flush inside bottom edge minY=-0.2351, Z=0.168)
        details.Children.Add(new GeometryModel3D(CreateBox(0.0, -0.2235, 0.168, 0.356, 0.022, 0.048), bezelMat) { BackMaterial = bezelMat });

        double[] ledXs = [-0.126, -0.042, 0.042, 0.126];
        for (int i = 0; i < 4; i++)
        {
            var em = new EmissiveMaterial(new SolidColorBrush(Colors.Transparent));
            _playerLedEmissives[i] = em;
            var ledMat = new MaterialGroup();
            ledMat.Children.Add(new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x28, 0x30, 0x3D))));
            ledMat.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), 56));
            ledMat.Children.Add(em);

            details.Children.Add(new GeometryModel3D(CreateBox(ledXs[i], -0.2305, 0.168, 0.034, 0.010, 0.026), ledMat) { BackMaterial = ledMat });
        }

        root.Children.Add(details);
    }

    private void RefreshIndicatorLeds()
    {
        if (_chargeLedEmissive?.Brush is SolidColorBrush chargeBrush)
        {
            if (_ledCharging)
                chargeBrush.Color = Color.FromRgb(0xF5, 0x9E, 0x0B); // Warm amber charging
            else if (_ledConnected && !_ledBluetooth)
                chargeBrush.Color = Color.FromArgb(145, 0x22, 0xC5, 0x5E); // Subtle USB ready green
            else
                chargeBrush.Color = Colors.Transparent;
        }

        if (_ledConnected)
        {
            for (int i = 0; i < 4; i++)
            {
                if (_playerLedEmissives[i]?.Brush is SolidColorBrush b)
                    b.Color = i == 0 ? Color.FromRgb(0x22, 0xC5, 0x5E) : Colors.Transparent;
            }
        }
        else
        {
            // Subtle Bluetooth scanning pulse across P1~P4 when disconnected
            double wave = (Math.Sin(_hoverPhase * 1.4) + 1.0) * 1.5; // 0..3
            for (int i = 0; i < 4; i++)
            {
                if (_playerLedEmissives[i]?.Brush is SolidColorBrush b)
                {
                    double dist = Math.Abs(wave - i);
                    byte alpha = (byte)Math.Clamp((int)((1.0 - Math.Min(1.0, dist)) * 185), 24, 185);
                    b.Color = Color.FromArgb(alpha, 0x38, 0xBD, 0xF8);
                }
            }
        }
    }

    private static MeshGeometry3D CreateBox(double cx, double cy, double cz, double sx, double sy, double sz)
    {
        double hx = sx * 0.5, hy = sy * 0.5, hz = sz * 0.5;
        var p = new Point3DCollection
        {
            new(cx - hx, cy - hy, cz + hz), new(cx + hx, cy - hy, cz + hz), new(cx + hx, cy + hy, cz + hz), new(cx - hx, cy + hy, cz + hz),
            new(cx - hx, cy - hy, cz - hz), new(cx + hx, cy - hy, cz - hz), new(cx + hx, cy + hy, cz - hz), new(cx - hx, cy + hy, cz - hz)
        };
        var idx = new Int32Collection
        {
            0,1,2, 0,2,3, // front
            5,4,7, 5,7,6, // back
            4,0,3, 4,3,7, // left
            1,5,6, 1,6,2, // right
            3,2,6, 3,6,7, // top
            4,5,1, 4,1,0  // bottom
        };
        p.Freeze(); idx.Freeze();
        return new MeshGeometry3D { Positions = p, TriangleIndices = idx };
    }

    private static MeshGeometry3D CreateCylinderY(double cx, double cy, double cz, double r, double h, int segs)
    {
        double hy = h * 0.5;
        var p = new Point3DCollection();
        var idx = new Int32Collection();

        int topCenter = 0;
        p.Add(new Point3D(cx, cy + hy, cz));
        int botCenter = 1;
        p.Add(new Point3D(cx, cy - hy, cz));

        for (int i = 0; i < segs; i++)
        {
            double a = i * 2.0 * Math.PI / segs;
            double x = cx + r * Math.Cos(a);
            double z = cz + r * Math.Sin(a);
            p.Add(new Point3D(x, cy + hy, z));
            p.Add(new Point3D(x, cy - hy, z));
        }

        for (int i = 0; i < segs; i++)
        {
            int next = (i + 1) % segs;
            int t0 = 2 + i * 2, b0 = t0 + 1;
            int t1 = 2 + next * 2, b1 = t1 + 1;
            idx.Add(topCenter); idx.Add(t1); idx.Add(t0);
            idx.Add(botCenter); idx.Add(b0); idx.Add(b1);
            idx.Add(t0); idx.Add(t1); idx.Add(b1);
            idx.Add(t0); idx.Add(b1); idx.Add(b0);
        }

        p.Freeze(); idx.Freeze();
        return new MeshGeometry3D { Positions = p, TriangleIndices = idx };
    }

    private void AddMeshSet(List<JMeshPart> parts, ControllerSkinDefinition skin, bool isJoyCon, bool isLeftJoyCon, double offsetX, double yawDeg)
    {
        var group = new Model3DGroup();
        var groupTx = new Transform3DGroup();
        if (Math.Abs(yawDeg) > 0.01)
            groupTx.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), yawDeg)));
        if (Math.Abs(offsetX) > 0.001)
            groupTx.Children.Add(new TranslateTransform3D(offsetX, 0, 0));
        group.Transform = groupTx;

        foreach (var part in parts)
        {
            var mesh = new MeshGeometry3D
            {
                Positions = part.Positions,
                Normals = part.Normals,
                TextureCoordinates = part.Uvs,
                TriangleIndices = part.Indices
            };

            var (diffuse, specular) = BuildPartMaterial(part.Name, part.Role, skin, isJoyCon, isLeftJoyCon);
            var emissive = new EmissiveMaterial(new SolidColorBrush(Colors.Transparent));

            var matGroup = new MaterialGroup();
            matGroup.Children.Add(diffuse);
            if (specular is not null)
                matGroup.Children.Add(specular);
            matGroup.Children.Add(emissive);

            var pressOffset = new TranslateTransform3D(0, 0, 0);
            var partTx = new Transform3DGroup();
            partTx.Children.Add(pressOffset);

            // Attach live 3D stick tilt pivot around the stick's centroid
            string nl = part.Name.ToLowerInvariant();
            if (!isJoyCon && (nl.Contains("lstick") || nl.Contains("stick_l_stem")))
            {
                partTx.Children.Add(new RotateTransform3D(_leftStickTiltX, part.Centroid));
                partTx.Children.Add(new RotateTransform3D(_leftStickTiltY, part.Centroid));
            }
            else if (!isJoyCon && (nl.Contains("rstick") || nl.Contains("stick_r_stem")))
            {
                partTx.Children.Add(new RotateTransform3D(_rightStickTiltX, part.Centroid));
                partTx.Children.Add(new RotateTransform3D(_rightStickTiltY, part.Centroid));
            }
            else if (isJoyCon && nl.Contains("stick_cap"))
            {
                partTx.Children.Add(new RotateTransform3D(isLeftJoyCon ? _leftStickTiltX : _rightStickTiltX, part.Centroid));
                partTx.Children.Add(new RotateTransform3D(isLeftJoyCon ? _leftStickTiltY : _rightStickTiltY, part.Centroid));
            }

            var model = new GeometryModel3D(mesh, matGroup)
            {
                BackMaterial = matGroup,
                Transform = partTx
            };
            group.Children.Add(model);

            string? btnKey = MapPartToButtonKey(part.Name, isJoyCon, isLeftJoyCon);
            string[] assocKeys = MapPartToAssociatedKeys(part.Name, isJoyCon, isLeftJoyCon, btnKey);
            var inst = new PartInstance
            {
                Name = part.Name,
                Role = part.Role,
                ButtonKey = btnKey,
                AssociatedKeys = assocKeys,
                Model = model,
                Diffuse = diffuse,
                Emissive = emissive,
                PressOffset = pressOffset,
                Centroid = part.Centroid
            };
            _activeParts.Add(inst);

            if (assocKeys.Length > 0)
            {
                _hitTestParts[model] = inst;
                foreach (string key in assocKeys)
                {
                    if (!_buttonParts.TryGetValue(key, out var list))
                    {
                        list = [];
                        _buttonParts[key] = list;
                    }
                    list.Add(inst);
                }
            }
        }

        _controllerGroup.Children.Add(group);
    }

    private static readonly Dictionary<string, ImageBrush> MatteGrainBrushCache = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, BitmapSource> MatteTexturedBitmapCache = new(StringComparer.Ordinal);

    /// <summary>
    /// Generates a seamless, tileable fine matte/frosted polycarbonate or elastomer micro-grain brush
    /// so grips, shells, sticks, and triggers display realistic tactile texture instead of flat plastic.
    /// </summary>
    private static Brush CreateMatteGrainBrush(Color baseColor, double grainStrength, double tileScale, int seed = 1337)
    {
        string key = $"{baseColor.R:X2}{baseColor.G:X2}{baseColor.B:X2}|{grainStrength:F1}|{tileScale:F3}|{seed}";
        if (MatteGrainBrushCache.TryGetValue(key, out var cached))
            return cached;

        const int size = 128;
        byte[] pixels = new byte[size * size * 4];
        var rng = new Random(seed ^ (baseColor.R << 16) ^ (baseColor.G << 8) ^ baseColor.B);

        // Pre-generate base noise and softly blend 2x2 micro-pebble clusters for natural frosted grain
        double[] raw = new double[size * size];
        for (int i = 0; i < raw.Length; i++)
            raw[i] = (rng.NextDouble() * 2.0 - 1.0);

        for (int y = 0; y < size; y++)
        {
            int yNext = (y + 1) & (size - 1);
            for (int x = 0; x < size; x++)
            {
                int xNext = (x + 1) & (size - 1);
                double nFine = raw[y * size + x];
                double nSoft = 0.25 * (raw[y * size + x] + raw[y * size + xNext] + raw[yNext * size + x] + raw[yNext * size + xNext]);
                // Subtle diagonal micro-sparkle + fine pebble contrast
                double delta = (0.68 * nFine + 0.32 * nSoft) * grainStrength;

                int idx = (y * size + x) * 4;
                pixels[idx + 0] = (byte)Math.Clamp((int)Math.Round(baseColor.B + delta * 0.96), 0, 255);
                pixels[idx + 1] = (byte)Math.Clamp((int)Math.Round(baseColor.G + delta * 0.99), 0, 255);
                pixels[idx + 2] = (byte)Math.Clamp((int)Math.Round(baseColor.R + delta * 1.02), 0, 255);
                pixels[idx + 3] = 255;
            }
        }

        var wb = new WriteableBitmap(size, size, 96, 96, PixelFormats.Bgra32, null);
        wb.WritePixels(new Int32Rect(0, 0, size, size), pixels, size * 4, 0);
        wb.Freeze();

        var brush = new ImageBrush(wb)
        {
            TileMode = TileMode.Tile,
            Stretch = Stretch.Fill,
            Viewport = new Rect(0, 0, tileScale, tileScale),
            ViewportUnits = BrushMappingMode.RelativeToBoundingBox
        };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
        brush.Freeze();
        MatteGrainBrushCache[key] = brush;
        return brush;
    }

    /// <summary>
    /// Overlays subtle frosted polycarbonate micro-grain onto artwork shell textures (e.g. Splatoon 3 / TOTK).
    /// </summary>
    private static BitmapSource ApplySubtleMatteGrain(BitmapSource source, string cacheKey, double grainStrength = 5.5)
    {
        if (MatteTexturedBitmapCache.TryGetValue(cacheKey, out var cached))
            return cached;

        try
        {
            var formatted = source.Format == PixelFormats.Bgra32
                ? source
                : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);

            int w = formatted.PixelWidth;
            int h = formatted.PixelHeight;
            int stride = w * 4;
            byte[] pixels = new byte[h * stride];
            formatted.CopyPixels(pixels, stride, 0);

            uint state = 2166136261u;
            foreach (char ch in cacheKey)
            {
                state ^= ch;
                state *= 16777619u;
            }
            if (state == 0) state = 0x9E3779B9u;
            int amp = Math.Max(1, (int)Math.Round(grainStrength));
            int span = amp * 2 + 1;
            for (int i = 0; i < pixels.Length; i += 4)
            {
                if (pixels[i + 3] == 0) continue;
                state ^= state << 13;
                state ^= state >> 17;
                state ^= state << 5;
                int d = (int)(state % (uint)span) - amp;
                int b = pixels[i + 0] + d;
                int g = pixels[i + 1] + d;
                int r = pixels[i + 2] + d;
                pixels[i + 0] = (byte)(b < 0 ? 0 : (b > 255 ? 255 : b));
                pixels[i + 1] = (byte)(g < 0 ? 0 : (g > 255 ? 255 : g));
                pixels[i + 2] = (byte)(r < 0 ? 0 : (r > 255 ? 255 : r));
            }

            var wb = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
            wb.WritePixels(new Int32Rect(0, 0, w, h), pixels, stride, 0);
            wb.Freeze();
            MatteTexturedBitmapCache[cacheKey] = wb;
            return wb;
        }
        catch
        {
            return source;
        }
    }

    /// <summary>
    /// Generates Nintendo Switch Pro style anti-slip micro-square / diamond grid grip texture
    /// with recessed micro-grooves, subtle raised-cell highlights, and fine matte elastomer grain.
    /// </summary>
    private static Brush CreateGripGridBrush(Color baseColor, double tileScale = 0.065, int seed = 201)
    {
        string key = $"grid|{baseColor.R:X2}{baseColor.G:X2}{baseColor.B:X2}|{tileScale:F3}|{seed}";
        if (MatteGrainBrushCache.TryGetValue(key, out var cached))
            return cached;

        const int size = 128;
        const double cell = 16.0; // 8x8 diagonal micro-squares per tile
        byte[] pixels = new byte[size * size * 4];
        var rng = new Random(seed ^ (baseColor.R << 16) ^ (baseColor.G << 8) ^ baseColor.B);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                // 45-degree rotated micro-square / diamond grip grid
                double u = ((x + y) % cell) / cell;
                double v = (((x - y) % cell) + cell) % cell / cell;
                double du = Math.Min(u, 1.0 - u);
                double dv = Math.Min(v, 1.0 - v);
                double edgeDist = Math.Min(du, dv);

                double shade;
                if (edgeDist < 0.12)
                {
                    // Recessed anti-slip micro-groove between squares
                    shade = -18.0 * (1.0 - edgeDist / 0.12);
                }
                else
                {
                    // Raised micro-square pad with subtle directional bevel (top-left catch light)
                    double bevel = (0.5 - u) * 7.5 + (0.5 - v) * 5.5;
                    double crown = 5.5;
                    shade = crown + bevel;
                }

                double grain = (rng.NextDouble() * 2.0 - 1.0) * 5.5;
                double delta = shade + grain;

                int idx = (y * size + x) * 4;
                pixels[idx + 0] = (byte)Math.Clamp((int)Math.Round(baseColor.B + delta * 0.96), 0, 255);
                pixels[idx + 1] = (byte)Math.Clamp((int)Math.Round(baseColor.G + delta * 0.99), 0, 255);
                pixels[idx + 2] = (byte)Math.Clamp((int)Math.Round(baseColor.R + delta * 1.02), 0, 255);
                pixels[idx + 3] = 255;
            }
        }

        var wb = new WriteableBitmap(size, size, 96, 96, PixelFormats.Bgra32, null);
        wb.WritePixels(new Int32Rect(0, 0, size, size), pixels, size * 4, 0);
        wb.Freeze();

        var brush = new ImageBrush(wb)
        {
            TileMode = TileMode.Tile,
            Stretch = Stretch.Fill,
            Viewport = new Rect(0, 0, tileScale, tileScale),
            ViewportUnits = BrushMappingMode.RelativeToBoundingBox
        };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
        brush.Freeze();
        MatteGrainBrushCache[key] = brush;
        return brush;
    }

    private static (DiffuseMaterial Diffuse, SpecularMaterial? Specular) BuildPartMaterial(
        string name, string role, ControllerSkinDefinition skin, bool isJoyCon, bool isLeftJoyCon)
    {
        string n = name.ToLowerInvariant();
        string r = role.ToLowerInvariant();

        if (!isJoyCon)
        {
            if (n.Contains("glyph") || r.Contains("glyph"))
                return (new DiffuseMaterial(new SolidColorBrush(ControllerSkinCatalog.ParseColor(skin.ProGlyphHex))),
                        new SpecularMaterial(new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)), 48));

            if (n == "shelltop")
            {
                var bmp = LoadTexture(skin.ProShellTextureUri);
                if (bmp is not null)
                {
                    var matteBmp = ApplySubtleMatteGrain(bmp, $"pro|{skin.ProShellTextureUri}", grainStrength: 5.5);
                    var ib = new ImageBrush(matteBmp) { Stretch = Stretch.Fill, ViewportUnits = BrushMappingMode.Absolute };
                    return (new DiffuseMaterial(ib),
                            new SpecularMaterial(new SolidColorBrush(Color.FromArgb(48, 240, 246, 255)), 28));
                }
                var topBrush = CreateMatteGrainBrush(ControllerSkinCatalog.ParseColor(skin.ProShellTopHex), grainStrength: 6.5, tileScale: 0.16, seed: 101);
                return (new DiffuseMaterial(topBrush),
                        new SpecularMaterial(new SolidColorBrush(Color.FromArgb(44, 225, 235, 250)), 26));
            }

            if (n == "shellbottom")
            {
                var botBrush = CreateMatteGrainBrush(ControllerSkinCatalog.ParseColor(skin.ProShellBottomHex), grainStrength: 7.5, tileScale: 0.14, seed: 102);
                return (new DiffuseMaterial(botBrush),
                        new SpecularMaterial(new SolidColorBrush(Color.FromArgb(18, 230, 238, 250)), 14));
            }

            if (n == "gripleft")
            {
                var gripL = CreateGripGridBrush(ControllerSkinCatalog.ParseColor(skin.ProGripLeftHex), tileScale: 0.065, seed: 201);
                return (new DiffuseMaterial(gripL),
                        new SpecularMaterial(new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)), 18));
            }

            if (n == "gripright")
            {
                var gripR = CreateGripGridBrush(ControllerSkinCatalog.ParseColor(skin.ProGripRightHex), tileScale: 0.065, seed: 202);
                return (new DiffuseMaterial(gripR),
                        new SpecularMaterial(new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)), 18));
            }

            if (n.Contains("ring"))
                return (new DiffuseMaterial(new SolidColorBrush(ControllerSkinCatalog.ParseColor(skin.ProRingHex))),
                        new SpecularMaterial(new SolidColorBrush(Color.FromArgb(115, 240, 245, 255)), 58));

            if (n.Contains("stick") || r.Contains("stick"))
            {
                var stickBrush = CreateMatteGrainBrush(ControllerSkinCatalog.ParseColor(skin.ProStickHex), grainStrength: 8.5, tileScale: 0.09, seed: 301);
                return (new DiffuseMaterial(stickBrush),
                        new SpecularMaterial(new SolidColorBrush(Color.FromArgb(16, 255, 255, 255)), 12));
            }

            if (n is "key_zl" or "key_zr" or "key_l" or "key_r")
            {
                var shBrush = CreateMatteGrainBrush(ControllerSkinCatalog.ParseColor(skin.ProShoulderHex), grainStrength: 5.5, tileScale: 0.18, seed: 401);
                return (new DiffuseMaterial(shBrush),
                        new SpecularMaterial(new SolidColorBrush(Color.FromArgb(36, 230, 238, 250)), 24));
            }

            // Glossy double-shot ABXY & crisp buttons for tactile contrast against matte shell
            return (new DiffuseMaterial(new SolidColorBrush(ControllerSkinCatalog.ParseColor(skin.ProButtonHex))),
                    new SpecularMaterial(new SolidColorBrush(Color.FromArgb(142, 255, 255, 255)), 76));
        }

        // Joy-Con L / R materials
        if (r.Contains("glyph") || n.Contains("glyph"))
            return (new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0xE2, 0xE8, 0xF0))), null);

        if (r.Contains("rail") || n.Contains("rail"))
            return (new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x22, 0x26, 0x2F))),
                    new SpecularMaterial(new SolidColorBrush(Color.FromArgb(130, 230, 240, 255)), 64));

        if (r.Contains("stick") || n.Contains("stick"))
        {
            var jcStick = CreateMatteGrainBrush(Color.FromRgb(0x18, 0x1B, 0x22), grainStrength: 8.0, tileScale: 0.10, seed: 501);
            return (new DiffuseMaterial(jcStick),
                    new SpecularMaterial(new SolidColorBrush(Color.FromArgb(14, 255, 255, 255)), 12));
        }

        if (r.Contains("grip") || r.Contains("shell"))
        {
            if (r.Contains("shell_bottom") && skin.JoyBackWhite)
            {
                var whiteBack = CreateMatteGrainBrush(Color.FromRgb(0xF3, 0xF2, 0xEE), grainStrength: 5.0, tileScale: 0.15, seed: 502);
                return (new DiffuseMaterial(whiteBack),
                        new SpecularMaterial(new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)), 18));
            }

            string? texUri = isLeftJoyCon ? skin.JoyLeftTextureUri : skin.JoyRightTextureUri;
            var bmp = LoadTexture(texUri);
            if (bmp is not null)
            {
                var matteBmp = ApplySubtleMatteGrain(bmp, $"jc|{texUri}", grainStrength: 5.0);
                var ib = new ImageBrush(matteBmp) { Stretch = Stretch.Fill };
                bool isTotk = string.Equals(skin.Id, ControllerSkinCatalog.TotkSkinId, StringComparison.OrdinalIgnoreCase);
                var specColor = isTotk ? Color.FromArgb(72, 255, 244, 210) : Color.FromArgb(74, 255, 255, 255);
                return (new DiffuseMaterial(ib),
                        new SpecularMaterial(new SolidColorBrush(specColor), isTotk ? 40 : 48));
            }

            string topHex = isLeftJoyCon ? skin.JoyLeftTopHex : skin.JoyRightTopHex;
            string? botHex = isLeftJoyCon ? skin.JoyLeftBottomHex : skin.JoyRightBottomHex;
            Brush shellBrush = botHex is not null
                ? new LinearGradientBrush(ControllerSkinCatalog.ParseColor(topHex), ControllerSkinCatalog.ParseColor(botHex), 90)
                : CreateMatteGrainBrush(ControllerSkinCatalog.ParseColor(topHex), grainStrength: 7.5, tileScale: 0.14, seed: isLeftJoyCon ? 601 : 602);
            return (new DiffuseMaterial(shellBrush),
                    new SpecularMaterial(new SolidColorBrush(Color.FromArgb(botHex is not null ? (byte)78 : (byte)34, 255, 255, 255)), 30));
        }

        return (new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x18, 0x1B, 0x22))),
                new SpecularMaterial(new SolidColorBrush(Color.FromArgb(115, 255, 255, 255)), 64));
    }

    private static string? MapPartToButtonKey(string partName, bool isJoyCon, bool isLeftJoyCon)
    {
        if (!isJoyCon)
        {
            if (partName.StartsWith("Key_", StringComparison.OrdinalIgnoreCase))
                return partName[4..];
            if (partName.StartsWith("Glyph_Key_", StringComparison.OrdinalIgnoreCase))
                return partName[10..];
            return null;
        }

        string nl = partName.ToLowerInvariant();
        if (nl.Contains("trigger")) return isLeftJoyCon ? "ZL" : "ZR";
        if (nl.Contains("bumper")) return isLeftJoyCon ? "L" : "R";
        if (nl.Contains("stick_cap")) return isLeftJoyCon ? "LStick" : "RStick";
        if (nl.Contains("home")) return "Home";
        if (nl.Contains("sys_button")) return isLeftJoyCon ? "Minus" : "Plus";
        if (nl.Contains("face_button")) return isLeftJoyCon ? "DpadUp" : "A";
        return null;
    }

    private static string[] MapPartToAssociatedKeys(string partName, bool isJoyCon, bool isLeftJoyCon, string? primaryKey)
    {
        if (isJoyCon)
        {
            string nl = partName.ToLowerInvariant();
            if (nl.Contains("face_button"))
                return isLeftJoyCon ? ["DpadUp", "DpadDown", "DpadLeft", "DpadRight"] : ["A", "B", "X", "Y"];
            if (nl.Contains("sys_button") && isLeftJoyCon)
                return ["Minus", "Capture"];
        }
        return string.IsNullOrEmpty(primaryKey) ? [] : [primaryKey];
    }

    private void RefreshButtonHighlights()
    {
        Color accent = ControllerSkinCatalog.ParseColor(_currentSkin.RipplePrimaryHex);
        foreach (var inst in _activeParts)
        {
            if (inst.AssociatedKeys.Length == 0) continue;
            bool isPressed = false;
            bool isSelected = false;
            bool isMultiSelected = false;
            foreach (string key in inst.AssociatedKeys)
            {
                if (_pressedButtons.Contains(key)) isPressed = true;
                if (string.Equals(_selectedButton, key, StringComparison.OrdinalIgnoreCase)) isSelected = true;
                if (_multiSelectedButtons.Contains(key, StringComparer.OrdinalIgnoreCase)) isMultiSelected = true;
            }

            // Physical 3D button depression when pressed!
            double depth = isPressed ? -0.028 : 0.0;
            bool isShoulder = inst.ButtonKey is "ZL" or "ZR" or "L" or "R";
            inst.PressOffset.OffsetY = isShoulder ? depth : 0;
            inst.PressOffset.OffsetZ = isShoulder ? 0 : depth;

            if (inst.Emissive.Brush is SolidColorBrush scb)
            {
                if (isPressed)
                    scb.Color = Color.FromArgb(200, accent.R, accent.G, accent.B);
                else if (isMultiSelected)
                    scb.Color = Color.FromArgb(165, 0x0E, 0xA5, 0xE9); // Bright cyan-blue for Ctrl multi-select
                else if (isSelected)
                    scb.Color = Color.FromArgb(115, accent.R, accent.G, accent.B);
                else
                    scb.Color = Colors.Transparent;
            }
        }
    }

    private void AttachFrameLoop(bool attach)
    {
        if (attach && !_loopAttached)
        {
            _lastTickMs = Environment.TickCount64;
            CompositionTarget.Rendering += OnFrame;
            _loopAttached = true;
        }
        else if (!attach && _loopAttached)
        {
            CompositionTarget.Rendering -= OnFrame;
            _loopAttached = false;
        }
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        if (!_animActive || Visibility != Visibility.Visible) return;
        long now = Environment.TickCount64;

        bool cameraMoving = Math.Abs(_targetYaw - _camYaw) > 0.015
            || Math.Abs(_targetPitch - _camPitch) > 0.015
            || Math.Abs(_targetDist - _camDist) > 0.0015
            || Math.Abs(_targetLookX - _lookX) > 0.0015
            || Math.Abs(_targetLookY - _lookY) > 0.0015
            || Math.Abs(_targetLookZ - _lookZ) > 0.0015;
        bool highRate = _entrancePlaying || cameraMoving || _isDragging || _isPanning;

        // When completely idle, throttle subtle levitation & LED blink to ~15Hz so idle GPU/CPU stays near zero.
        if (!highRate)
        {
            if (!_ledConnected)
            {
                int scanPhase = (int)((now / 260) % 4);
                if (scanPhase != _lastLedScanPhase)
                {
                    _lastLedScanPhase = scanPhase;
                    RefreshIndicatorLeds();
                }
            }
            if (!SystemParameters.ClientAreaAnimation)
            {
                _hoverOffset.OffsetY = 0;
                return;
            }
            if (now - _lastIdleHoverMs < 66) return;
            double idleDt = Math.Clamp((now - _lastIdleHoverMs) / 1000.0, 0.01, 0.2);
            _lastIdleHoverMs = now;
            _lastTickMs = now;
            _hoverPhase += idleDt * 1.9;
            _hoverOffset.OffsetY = Math.Sin(_hoverPhase) * 0.026;
            return;
        }

        double dt = Math.Clamp((now - _lastTickMs) / 1000.0, 0.0, 0.05);
        _lastTickMs = now;
        _lastIdleHoverMs = now;

        // 1. Hero spin-in + scale-up entrance animation
        if (_entrancePlaying)
        {
            if (!SystemParameters.ClientAreaAnimation)
            {
                _entrancePlaying = false;
                _entranceScale.ScaleX = _entranceScale.ScaleY = _entranceScale.ScaleZ = 1.0;
                _entranceSpinY.Angle = 0;
            }
            else
            {
                _entranceElapsed += dt;
                double t = Math.Clamp(_entranceElapsed / EntranceDurationSec, 0.0, 1.0);
                double ease = 1.0 - Math.Pow(1.0 - t, 3.0);
                double sc = 0.05 + 0.95 * ease;
                _entranceScale.ScaleX = sc;
                _entranceScale.ScaleY = sc;
                _entranceScale.ScaleZ = sc;
                _entranceSpinY.Angle = -240.0 * (1.0 - ease);
                if (t >= 1.0)
                {
                    _entrancePlaying = false;
                    _entranceScale.ScaleX = _entranceScale.ScaleY = _entranceScale.ScaleZ = 1.0;
                    _entranceSpinY.Angle = 0;
                }
            }
        }

        // 2. Gentle floating levitation & live Bluetooth LED scan animation
        if (SystemParameters.ClientAreaAnimation)
        {
            _hoverPhase += dt * 1.9;
            _hoverOffset.OffsetY = Math.Sin(_hoverPhase) * 0.026;
        }
        else
        {
            _hoverOffset.OffsetY = 0;
        }
        if (!_ledConnected)
        {
            int scanPhase = (int)((now / 260) % 4);
            if (scanPhase != _lastLedScanPhase)
            {
                _lastLedScanPhase = scanPhase;
                RefreshIndicatorLeds();
            }
        }

        // 3. Smooth damped camera orbit, pan & zoom (snap cleanly once settled)
        if (cameraMoving)
        {
            double lerp = 1.0 - Math.Exp(-dt * 9.5);
            _camYaw += (_targetYaw - _camYaw) * lerp;
            _camPitch += (_targetPitch - _camPitch) * lerp;
            _camDist += (_targetDist - _camDist) * lerp;
            _lookX += (_targetLookX - _lookX) * lerp;
            _lookY += (_targetLookY - _lookY) * lerp;
            _lookZ += (_targetLookZ - _lookZ) * lerp;
            if (Math.Abs(_targetYaw - _camYaw) <= 0.015) _camYaw = _targetYaw;
            if (Math.Abs(_targetPitch - _camPitch) <= 0.015) _camPitch = _targetPitch;
            if (Math.Abs(_targetDist - _camDist) <= 0.0015) _camDist = _targetDist;
            if (Math.Abs(_targetLookX - _lookX) <= 0.0015) _lookX = _targetLookX;
            if (Math.Abs(_targetLookY - _lookY) <= 0.0015) _lookY = _targetLookY;
            if (Math.Abs(_targetLookZ - _lookZ) <= 0.0015) _lookZ = _targetLookZ;
            UpdateCameraTransform();
        }
    }

    private void UpdateCameraTransform()
    {
        double yawRad = _camYaw * Math.PI / 180.0;
        double pitchRad = _camPitch * Math.PI / 180.0;
        double cosP = Math.Cos(pitchRad);

        double cx = _lookX + _camDist * Math.Sin(yawRad) * cosP;
        double cy = _lookY + _camDist * Math.Sin(pitchRad);
        double cz = _lookZ + _camDist * Math.Cos(yawRad) * cosP;

        _camera.Position = new Point3D(cx, cy, cz);
        _camera.LookDirection = new Vector3D(_lookX - cx, _lookY - cy, _lookZ - cz);
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ClearSelection(resetCamera: true);
            EmptySpaceClicked?.Invoke();
            return;
        }
        _isPanning = false;
        _isDragging = true;
        _dragMoved = false;
        _dragOrigin = e.GetPosition(this);
        _dragStart = _dragOrigin;
        CaptureMouse();
    }

    private void OnRightMouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _isDragging = false;
        _isPanning = true;
        _dragMoved = false;
        _dragOrigin = e.GetPosition(this);
        _dragStart = _dragOrigin;
        Cursor = System.Windows.Input.Cursors.SizeAll;
        CaptureMouse();
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDragging && !_isPanning) return;
        Point cur = e.GetPosition(this);
        double dx = cur.X - _dragStart.X;
        double dy = cur.Y - _dragStart.Y;
        double totalDx = cur.X - _dragOrigin.X;
        double totalDy = cur.Y - _dragOrigin.Y;
        if (totalDx * totalDx + totalDy * totalDy > 16.0)
            _dragMoved = true;

        _dragStart = cur;
        if (_dragMoved)
            _isHeroFramed = false;

        if (_isPanning)
        {
            double yawRad = _camYaw * Math.PI / 180.0;
            double pitchRad = _camPitch * Math.PI / 180.0;
            double sinY = Math.Sin(yawRad), cosY = Math.Cos(yawRad);
            double sinP = Math.Sin(pitchRad), cosP = Math.Cos(pitchRad);

            double rightX = cosY, rightZ = -sinY;
            double upX = -sinY * sinP, upY = cosP, upZ = -cosY * sinP;
            double panScale = _camDist * 0.00185;

            _targetLookX = Math.Clamp(_targetLookX - rightX * dx * panScale + upX * dy * panScale, -2.8, 2.8);
            _targetLookY = Math.Clamp(_targetLookY + upY * dy * panScale, -2.2, 2.2);
            _targetLookZ = Math.Clamp(_targetLookZ - rightZ * dx * panScale + upZ * dy * panScale, -2.8, 2.8);
            return;
        }

        _targetYaw = (_targetYaw - dx * 0.45);
        _targetPitch = Math.Clamp(_targetPitch + dy * 0.35, -55, 72);
    }

    private void OnRightMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isPanning) return;
        e.Handled = true;
        _isPanning = false;
        Cursor = null;
        ReleaseMouseCapture();
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        ReleaseMouseCapture();

        if (!_dragMoved)
        {
            Point pt = e.GetPosition(_viewport);
            string? hitKey = null;
            VisualTreeHelper.HitTest(
                _viewport,
                null,
                result =>
                {
                    if (result is RayMeshGeometry3DHitTestResult r3d && r3d.ModelHit is GeometryModel3D gm &&
                        _hitTestParts.TryGetValue(gm, out PartInstance? part))
                    {
                        Point3D localHit = ComputeMeshLocalHitPoint(r3d);
                        hitKey = ResolveHitButtonKey(part, localHit);
                        return HitTestResultBehavior.Stop;
                    }
                    return HitTestResultBehavior.Continue;
                },
                new PointHitTestParameters(pt));

            if (!string.IsNullOrEmpty(hitKey))
            {
                bool ctrlHeld = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
                if (ctrlHeld)
                {
                    if (_multiSelectedButtons.Count == 0
                        && !string.IsNullOrEmpty(_selectedButton)
                        && !string.Equals(_selectedButton, "LeftStick", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(_selectedButton, "RightStick", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(_selectedButton, hitKey, StringComparison.OrdinalIgnoreCase))
                    {
                        _multiSelectedButtons.Add(_selectedButton);
                    }
                    _selectedButton = null;
                    int existingIdx = _multiSelectedButtons.FindIndex(k => string.Equals(k, hitKey, StringComparison.OrdinalIgnoreCase));
                    if (existingIdx >= 0)
                        _multiSelectedButtons.RemoveAt(existingIdx);
                    else if (_multiSelectedButtons.Count < 4)
                        _multiSelectedButtons.Add(hitKey);
                    else
                    {
                        MultiSelectionLimitReached?.Invoke(4);
                        return;
                    }
                    RefreshButtonHighlights();
                    MultiSelectionChanged?.Invoke(_multiSelectedButtons.ToList());
                }
                else
                {
                    if (_multiSelectedButtons.Count > 0)
                    {
                        _multiSelectedButtons.Clear();
                        MultiSelectionChanged?.Invoke(Array.Empty<string>());
                    }
                    FocusButton(hitKey);
                    ButtonClicked?.Invoke(hitKey);
                }
            }
            else
            {
                // Clicked empty background or non-button shell -> cancel selection
                ClearSelection(resetCamera: false);
                EmptySpaceClicked?.Invoke();
            }
        }
    }

    private static Point3D ComputeMeshLocalHitPoint(RayMeshGeometry3DHitTestResult r3d)
    {
        var positions = r3d.MeshHit?.Positions;
        if (positions is not null &&
            r3d.VertexIndex1 >= 0 && r3d.VertexIndex1 < positions.Count &&
            r3d.VertexIndex2 >= 0 && r3d.VertexIndex2 < positions.Count &&
            r3d.VertexIndex3 >= 0 && r3d.VertexIndex3 < positions.Count)
        {
            Point3D p1 = positions[r3d.VertexIndex1];
            Point3D p2 = positions[r3d.VertexIndex2];
            Point3D p3 = positions[r3d.VertexIndex3];
            double w1 = r3d.VertexWeight1;
            double w2 = r3d.VertexWeight2;
            double w3 = r3d.VertexWeight3;
            return new Point3D(
                p1.X * w1 + p2.X * w2 + p3.X * w3,
                p1.Y * w1 + p2.Y * w2 + p3.Y * w3,
                p1.Z * w1 + p2.Z * w2 + p3.Z * w3);
        }
        return r3d.PointHit;
    }

    private static string? ResolveHitButtonKey(PartInstance part, Point3D localHit)
        => ResolveHitButtonKey(part.Name, part.ButtonKey, part.Centroid, localHit);

    // Calibrated front-face diamond centers for merged Joy-Con face_button meshes
    // (raw part.Centroid is pulled off-center by bundled SL/SR rail keys and stick-well geometry).
    private const double JoyConRFaceCenterX = 0.0065;
    private const double JoyConRFaceCenterY = 0.4835;
    private const double JoyConLFaceCenterX = -0.0065;
    private const double JoyConLFaceCenterY = -0.0633;
    private const double JoyConFaceClusterMaxRadiusSq = 0.24 * 0.24;
    private const double JoyConFrontMinZ = 0.05;

    internal static string? ResolveHitButtonKey(string partName, string? primaryKey, Point3D centroid, Point3D localHit)
    {
        string nl = partName.ToLowerInvariant();

        // Joy-Con R merged face_button cluster -> resolve A / B / X / Y around true ABXY diamond center
        if (nl.Contains("face_button") && string.Equals(primaryKey, "A", StringComparison.OrdinalIgnoreCase))
        {
            if (localHit.Z < JoyConFrontMinZ) return null;
            double dx = localHit.X - JoyConRFaceCenterX;
            double dy = localHit.Y - JoyConRFaceCenterY;
            if (dx * dx + dy * dy > JoyConFaceClusterMaxRadiusSq) return null;
            if (Math.Abs(dy) >= Math.Abs(dx))
                return dy >= 0 ? "X" : "B";
            return dx >= 0 ? "A" : "Y";
        }

        // Joy-Con L merged face_button cluster -> resolve D-Pad around true D-Pad diamond center
        if (nl.Contains("face_button") && string.Equals(primaryKey, "DpadUp", StringComparison.OrdinalIgnoreCase))
        {
            if (localHit.Z < JoyConFrontMinZ) return null;
            double dx = localHit.X - JoyConLFaceCenterX;
            double dy = localHit.Y - JoyConLFaceCenterY;
            if (dx * dx + dy * dy > JoyConFaceClusterMaxRadiusSq) return null;
            if (Math.Abs(dy) >= Math.Abs(dx))
                return dy >= 0 ? "DpadUp" : "DpadDown";
            return dx >= 0 ? "DpadRight" : "DpadLeft";
        }

        // Joy-Con L merged sys_button -> Minus (upper) vs Capture (lower)
        if (nl.Contains("sys_button") && string.Equals(primaryKey, "Minus", StringComparison.OrdinalIgnoreCase))
        {
            if (localHit.Z < JoyConFrontMinZ) return null;
            double dy = localHit.Y - centroid.Y;
            return dy >= 0 ? "Minus" : "Capture";
        }

        return primaryKey;
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        _isHeroFramed = false;
        _targetDist = Math.Clamp(_targetDist - (e.Delta / 120.0) * 0.28, 2.1, 8.8);
    }
}
