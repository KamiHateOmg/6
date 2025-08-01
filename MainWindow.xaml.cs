using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Diagnostics;
using System.Linq;
using Microsoft.Win32;
using System.Threading;
using System.Windows.Controls;
using System.Windows.Shapes;
using System.Collections.Generic;
using IOPath = System.IO.Path;
using Path = System.IO.Path;
using PremiumLoader.Integration;
using PremiumLoader.Api;

namespace PremiumLoader
{
    public partial class MainWindow : Window
    {
        private readonly LoadingService _loadingService;
        private readonly SubscriptionChecker _subscriptionChecker;
        private bool _isLoading = false;
        private DispatcherTimer? _statusDotTimer;
        private DispatcherTimer? _processWatchTimer;
        private DispatcherTimer? _subscriptionCheckTimer;
        private bool _gameDetected = false;
        private bool _injectionStarted = false;
        private Random _random = new Random();

        public MainWindow()
        {
            InitializeComponent();
            _loadingService = new LoadingService();
            
            // For now, we'll create a basic API client here
            // In a full implementation, this would be passed from the login window
            var apiClient = new WebApiClient("http://localhost:3000");
            _subscriptionChecker = new SubscriptionChecker(apiClient);
            
            InitializeUI();
            StartPeriodicSubscriptionCheck();
            
            // Set up window positioning
            this.Left = -10000;
            this.Top = -10000;
            this.ShowInTaskbar = false;
            this.WindowState = WindowState.Minimized;
            
            this.Loaded += OnWindowLoaded;
        }

        private async void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            Console.WriteLine("MainWindow loaded, starting Steam check...");
            
            this.Visibility = Visibility.Hidden;
            
            try
            {
                await CheckAndCloseSteamBeforeLoader();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error in OnWindowLoaded: {ex.Message}");
                MessageBox.Show($"Error during startup: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void InitializeUI()
        {
            UpdateStatus("Ready", Colors.LimeGreen, "System ready for loading");
            StartStatusDotAnimation();
        }

        private void StartPeriodicSubscriptionCheck()
        {
            _subscriptionCheckTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMinutes(30) // Check every 30 minutes
            };
            
            _subscriptionCheckTimer.Tick += async (s, e) =>
            {
                try
                {
                    var status = await _subscriptionChecker.CheckSubscriptionAsync();
                    if (!status.IsActive)
                    {
                        await HandleSubscriptionExpired();
                    }
                    else if (status.IsExpiringSoon)
                    {
                        ShowExpirationWarning(status);
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Subscription check error: {ex.Message}");
                    // Don't show error to user for background checks
                }
            };
            
            _subscriptionCheckTimer.Start();
        }

        private async Task HandleSubscriptionExpired()
        {
            _subscriptionCheckTimer?.Stop();
            
            MessageBox.Show(
                "Your subscription has expired or is no longer valid.\n\nPlease login again to continue.",
                "Subscription Expired",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            
            // Return to login
            var apiClient = new WebApiClient("http://localhost:3000");
            var subscriptionChecker = new SubscriptionChecker(apiClient);
            var loginWindow = new LoginWindow(apiClient, subscriptionChecker);
            
            loginWindow.Show();
            this.Close();
        }

        private void ShowExpirationWarning(SubscriptionStatus status)
        {
            var result = MessageBox.Show(
                $"Your subscription expires in {status.DaysRemaining} days ({status.ExpiresAt:MMM dd, yyyy}).\n\nWould you like to continue using the loader?",
                "Subscription Expiring Soon",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            
            if (result == MessageBoxResult.No)
            {
                Application.Current.Shutdown();
            }
        }

        private async Task CheckAndCloseSteamBeforeLoader()
        {
            try
            {
                Console.WriteLine("Checking for Steam processes before showing loader...");
                var steamProcesses = Process.GetProcessesByName("steam").ToList();
                
                if (steamProcesses.Any())
                {
                    Console.WriteLine($"Found {steamProcesses.Count} Steam process(es). Closing them...");
                    
                    foreach (var process in steamProcesses)
                    {
                        try
                        {
                            process.Kill();
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"Error killing Steam process: {ex.Message}");
                        }
                    }
                    
                    Console.WriteLine("Waiting 2 seconds for Steam to fully close...");
                    await Task.Delay(2000);
                    
                    var remainingProcesses = Process.GetProcessesByName("steam");
                    if (remainingProcesses.Length > 0)
                    {
                        Console.WriteLine($"Warning: {remainingProcesses.Length} Steam process(es) still running");
                    }
                    else
                    {
                        Console.WriteLine("Steam processes closed successfully.");
                    }
                    
                    var result = MessageBox.Show(
                        "Steam has been closed for security reasons.\n\nThis ensures the loader can operate safely without interference.\n\nClick OK to show the CS2 Loader.",
                        "Steam Closed - Security Measure",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
                else
                {
                    Console.WriteLine("No Steam processes found.");
                    
                    var result = MessageBox.Show(
                        "Steam check completed.\n\nClick OK to show the CS2 Loader.",
                        "CS2 Loader Ready",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
                
                ShowLoader();
                
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error during Steam check: {ex.Message}");
                var result = MessageBox.Show(
                    $"Error during initialization: {ex.Message}\n\nClick OK to continue anyway.",
                    "Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                
                ShowLoader();
            }
        }

        private void ShowLoader()
        {
            Console.WriteLine("Showing CS2 Loader interface...");

            this.Left = (SystemParameters.PrimaryScreenWidth - 1200) / 2;
            this.Top = (SystemParameters.PrimaryScreenHeight - 800) / 2;
            this.WindowState = WindowState.Normal;
            this.Visibility = Visibility.Visible;
            this.ShowInTaskbar = true;
            
            this.Activate();
            this.Topmost = true;
            this.Focus();
            
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            timer.Tick += (s, e) =>
            {
                this.Topmost = false;
                timer.Stop();
            };
            timer.Start();

            AnimateWindowEntry();
            Console.WriteLine("CS2 Loader is now ready for use.");
        }

        private async Task PerformLoading()
        {
            _isLoading = true;
            
            try
            {
                // Verify subscription before starting
                var subscriptionStatus = await _subscriptionChecker.CheckSubscriptionAsync();
                if (!subscriptionStatus.IsActive)
                {
                    UpdateStatus("Error", Colors.Red, "Subscription expired or invalid");
                    MessageBox.Show(
                        "Your subscription is no longer active. Please login again.",
                        "Subscription Required",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                    
                    await HandleSubscriptionExpired();
                    return;
                }

                Console.WriteLine($"Subscription verified: {subscriptionStatus.ProductName} (expires: {subscriptionStatus.ExpiresAt})");
                
                await InitialLoadingPhase();
                await HideMainUIAndShowProgress();
                await StartSteamWithCS2();
                await WaitForGameStart();
                await WaitAndInject();
                await CloseApplication();
            }
            catch (Exception ex)
            {
                UpdateStatus("Error", Colors.Red, $"Loading error: {ex.Message}");
                PlayErrorFeedback();
                _isLoading = false;
                LoadButton.IsEnabled = true;
                LoadButton.Content = "LOAD NOW";
                ProgressBar.Visibility = Visibility.Collapsed;
            }
        }

        // Keep all the existing loading methods from the original MainWindow.xaml.cs
        // (InitialLoadingPhase, AnimateLoadingPhase, HideMainUIAndShowProgress, etc.)
        // I'll include the key ones here:

        private async Task InitialLoadingPhase()
        {
            Console.WriteLine("=== Phase 1: Initial Loading ===");
            
            LoadButton.IsEnabled = false;
            LoadButton.Content = "LOADING...";
            
            ProgressBar.Visibility = Visibility.Visible;

            var random = new Random();
            int delay = random.Next(5000, 10001);
            Console.WriteLine($"Enhanced loading for {delay}ms...");

            await AnimateLoadingPhase("Analyzing", "Analyzing system configuration...", delay / 4, Colors.Orange);
            await AnimateLoadingPhase("Preparing", "Preparing security bypass modules...", delay / 4, Colors.Yellow);
            await AnimateLoadingPhase("Configuring", "Configuring injection parameters...", delay / 4, Colors.CornflowerBlue);
            await AnimateLoadingPhase("Initializing", "Initializing loader subsystems...", delay / 4, Colors.Purple);
        }

        private async Task AnimateLoadingPhase(string phase, string message, int duration, Color statusColor)
        {
            UpdateStatus(phase, statusColor, message);
            await Task.Delay(duration);
        }

        private async Task HideMainUIAndShowProgress()
        {
            Console.WriteLine("=== Phase 2: Hiding Main UI ===");
            this.Visibility = Visibility.Hidden;
            await ShowStandaloneProgressBar();
        }

        private async Task ShowStandaloneProgressBar()
        {
            Console.WriteLine("Showing enhanced standalone progress bar...");
            
            var progressWindow = new Window
            {
                Title = "CS2 Loader",
                Width = 450,
                Height = 180,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = System.Windows.Media.Brushes.Transparent,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                Topmost = true,
                ShowInTaskbar = false
            };
            
            var progressBorder = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(240, 22, 27, 34)),
                CornerRadius = new CornerRadius(20),
                Padding = new Thickness(40, 30, 40, 30),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                BorderBrush = new SolidColorBrush(Color.FromArgb(100, 88, 166, 255)),
                BorderThickness = new Thickness(1),
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Colors.Black,
                    Direction = 270,
                    ShadowDepth = 15,
                    BlurRadius = 40,
                    Opacity = 0.9
                }
            };
            
            var progressStack = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            
            var progressText = new TextBlock
            {
                Text = "Initializing Steam Integration...",
                Foreground = new SolidColorBrush(Colors.White),
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 0, 0, 25),
                UseLayoutRounding = true,
                SnapsToDevicePixels = true
            };
            
            var progressBarCustom = new ProgressBar
            {
                Width = 320,
                Height = 12,
                Background = new SolidColorBrush(Color.FromArgb(255, 48, 54, 61)),
                Foreground = new LinearGradientBrush(
                    new GradientStopCollection
                    {
                        new GradientStop(Color.FromArgb(255, 88, 166, 255), 0),
                        new GradientStop(Color.FromArgb(255, 168, 85, 247), 1)
                    }, 0),
                IsIndeterminate = true,
                Style = null
            };
            
            var phaseText = new TextBlock
            {
                Text = "Preparing advanced systems...",
                Foreground = new SolidColorBrush(Color.FromArgb(180, 255, 255, 255)),
                FontSize = 13,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 15, 0, 0),
                UseLayoutRounding = true,
                SnapsToDevicePixels = true
            };
            
            progressStack.Children.Add(progressText);
            progressStack.Children.Add(progressBarCustom);
            progressStack.Children.Add(phaseText);
            progressBorder.Child = progressStack;
            progressWindow.Content = progressBorder;
            
            progressWindow.Show();
            
            var textPhrases = new[]
            {
                "Initializing Steam Integration...",
                "Configuring Security Protocols...",
                "Preparing Injection Framework...",
                "Finalizing System Parameters..."
            };
            
            var random = new Random();
            int totalDuration = random.Next(8000, 15001);
            int phaseTime = totalDuration / textPhrases.Length;
            
            for (int i = 0; i < textPhrases.Length; i++)
            {
                if (i > 0)
                {
                    var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(300));
                    fadeOut.Completed += (s, e) =>
                    {
                        progressText.Text = textPhrases[i];
                        var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300));
                        progressText.BeginAnimation(OpacityProperty, fadeIn);
                    };
                    progressText.BeginAnimation(OpacityProperty, fadeOut);
                }
                
                await Task.Delay(phaseTime);
            }
            
            progressWindow.Close();
        }

        private async Task StartSteamWithCS2()
        {
            Console.WriteLine("=== Phase 3: Starting Steam with CS2 ===");
            
            try
            {
                string steamPath = GetSteamPath();
                if (string.IsNullOrEmpty(steamPath))
                {
                    throw new Exception("Steam installation not found");
                }
                
                Console.WriteLine($"Found Steam at: {steamPath}");
                
                var steamProcess = new ProcessStartInfo
                {
                    FileName = steamPath,
                    Arguments = "steam://nav/games/details/730",
                    UseShellExecute = true
                };
                
                Process.Start(steamProcess);
                Console.WriteLine("Steam started with CS2 page");
                
                Console.WriteLine("Waiting for Steam to fully initialize...");
                await Task.Delay(8000);
                
                Console.WriteLine("Steam should now be showing the CS2 page");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error starting Steam: {ex.Message}");
                throw;
            }
        }

        private string GetSteamPath()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                {
                    var steamPath = key?.GetValue("SteamExe") as string;
                    if (!string.IsNullOrEmpty(steamPath) && File.Exists(steamPath))
                    {
                        return steamPath;
                    }
                }
                
                string[] commonPaths = {
                    @"C:\Program Files (x86)\Steam\steam.exe",
                    @"C:\Program Files\Steam\steam.exe",
                    @"D:\Steam\steam.exe",
                    @"E:\Steam\steam.exe"
                };
                
                foreach (string path in commonPaths)
                {
                    if (File.Exists(path))
                    {
                        return path;
                    }
                }
                
                return null;
            }
            catch
            {
                return null;
            }
        }

        private async Task WaitForGameStart()
        {
            Console.WriteLine("=== Phase 4: Waiting for Game Start ===");
            
            MessageBox.Show(
                "Steam has been opened with the CS2 library page.\n\nPlease start Counter-Strike 2 now.\n\nThe loader will automatically detect when the game starts.",
                "Start Counter-Strike 2",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            
            _gameDetected = false;
            _processWatchTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(2)
            };
            
            _processWatchTimer.Tick += async (s, e) =>
            {
                var cs2Processes = Process.GetProcessesByName("cs2");
                if (cs2Processes.Length > 0 && !_gameDetected && !_injectionStarted)
                {
                    Console.WriteLine("CS2 process detected! Waiting for main window...");
                    
                    _processWatchTimer?.Stop();
                    _gameDetected = true;
                    _injectionStarted = true;
                    
                    bool windowFound = false;
                    int windowWaitAttempts = 0;
                    
                    while (!windowFound && windowWaitAttempts < 30)
                    {
                        await Task.Delay(2000);
                        windowWaitAttempts++;
                        
                        var processes = Process.GetProcessesByName("cs2");
                        foreach (var proc in processes)
                        {
                            if (proc.MainWindowHandle != IntPtr.Zero && !string.IsNullOrEmpty(proc.MainWindowTitle))
                            {
                                windowFound = true;
                                Console.WriteLine($"CS2 window found: '{proc.MainWindowTitle}'");
                                break;
                            }
                        }
                        
                        if (!windowFound)
                        {
                            Console.WriteLine($"Waiting for CS2 window... attempt {windowWaitAttempts}/30");
                        }
                    }
                    
                    if (windowFound)
                    {
                        Console.WriteLine("CS2 window detected! Playing enhanced notification...");
                        PlayEnhancedBeepSound();
                        await WaitAndInject();
                    }
                    else
                    {
                        Console.WriteLine("CS2 process found but window not detected, resetting detection...");
                        _gameDetected = false;
                        _injectionStarted = false;
                        _processWatchTimer?.Start();
                    }
                }
            };
            
            _processWatchTimer.Start();
            Console.WriteLine("Monitoring for CS2 process...");
            
            while (!_gameDetected)
            {
                await Task.Delay(500);
            }
        }

        private void PlayEnhancedBeepSound()
        {
            try
            {
                Task.Run(() =>
                {
                    Console.Beep(800, 150);
                    Thread.Sleep(50);
                    Console.Beep(1000, 150);
                    Thread.Sleep(50);
                    Console.Beep(1200, 200);
                });
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Could not play enhanced beep: {ex.Message}");
                try
                {
                    System.Media.SystemSounds.Asterisk.Play();
                }
                catch { }
            }
        }

        private async Task WaitAndInject()
        {
            Console.WriteLine("=== Phase 5: Waiting for Lobby and Injecting ===");
            
            var random = new Random();
            int waitTime = random.Next(40000, 60001);
            Console.WriteLine($"Waiting {waitTime}ms for user to reach lobby...");
            
            await Task.Delay(waitTime);
            
            Console.WriteLine("Performing injection...");
            
            try
            {
                string dllPath = GetDllPath();
                
                if (string.IsNullOrEmpty(dllPath) || !File.Exists(dllPath))
                {
                    throw new Exception("DLL file not found");
                }
                
                bool success = await Task.Run(() => _loadingService.LoadDll(dllPath));
                
                if (success)
                {
                    Console.WriteLine("Injection successful!");
                    PlaySuccessSound();
                    await CloseApplication();
                }
                else
                {
                    throw new Exception("Injection failed");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Injection error: {ex.Message}");
                MessageBox.Show(
                    $"Loading failed: {ex.Message}",
                    "Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void PlaySuccessSound()
        {
            try
            {
                Task.Run(() =>
                {
                    Console.Beep(1000, 100);
                    Thread.Sleep(25);
                    Console.Beep(1200, 100);
                    Thread.Sleep(25);
                    Console.Beep(1500, 150);
                });
            }
            catch 
            {
                System.Media.SystemSounds.Exclamation.Play();
            }
        }

        private async Task CloseApplication()
        {
            Console.WriteLine("=== Phase 6: Closing Application ===");
            await Task.Delay(1000);
            Application.Current.Shutdown();
        }

        private void AnimateWindowEntry()
        {
            this.Opacity = 0;
            var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(1000))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            this.BeginAnimation(OpacityProperty, fadeIn);

            var scaleInStoryboard = new Storyboard();
            
            var scaleXAnimation = new DoubleAnimation(0.8, 1, TimeSpan.FromMilliseconds(1200))
            {
                EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 }
            };
            
            var scaleYAnimation = new DoubleAnimation(0.8, 1, TimeSpan.FromMilliseconds(1200))
            {
                EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 }
            };
            
            Storyboard.SetTarget(scaleXAnimation, CardScaleTransform);
            Storyboard.SetTargetProperty(scaleXAnimation, new PropertyPath(ScaleTransform.ScaleXProperty));
            
            Storyboard.SetTarget(scaleYAnimation, CardScaleTransform);
            Storyboard.SetTargetProperty(scaleYAnimation, new PropertyPath(ScaleTransform.ScaleYProperty));
            
            scaleInStoryboard.Children.Add(scaleXAnimation);
            scaleInStoryboard.Children.Add(scaleYAnimation);
            
            scaleInStoryboard.Begin();
        }

        private void StartStatusDotAnimation()
        {
            _statusDotTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(3000)
            };
            _statusDotTimer.Tick += (s, e) =>
            {
                var pulseStoryboard = new Storyboard();
                
                var pulseAnimation = new DoubleAnimationUsingKeyFrames();
                pulseAnimation.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(0))));
                pulseAnimation.KeyFrames.Add(new EasingDoubleKeyFrame(1.6, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(400)))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
                pulseAnimation.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(800)))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
                });
                
                Storyboard.SetTarget(pulseAnimation, StatusDotScale);
                Storyboard.SetTargetProperty(pulseAnimation, new PropertyPath(ScaleTransform.ScaleXProperty));
                
                var pulseAnimationY = pulseAnimation.Clone();
                Storyboard.SetTarget(pulseAnimationY, StatusDotScale);
                Storyboard.SetTargetProperty(pulseAnimationY, new PropertyPath(ScaleTransform.ScaleYProperty));
                
                pulseStoryboard.Children.Add(pulseAnimation);
                pulseStoryboard.Children.Add(pulseAnimationY);
                pulseStoryboard.Begin();
            };
            _statusDotTimer.Start();
        }

        private void UpdateStatus(string status, Color indicatorColor, string message)
        {
            var statusStoryboard = new Storyboard();
            
            var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(250));
            Storyboard.SetTarget(fadeOut, StatusIndicator);
            Storyboard.SetTargetProperty(fadeOut, new PropertyPath(OpacityProperty));
            
            statusStoryboard.Children.Add(fadeOut);
            statusStoryboard.Completed += (s, e) =>
            {
                StatusText.Text = status.ToUpper();
                StatusMessage.Text = message;
                
                var statusBrush = GetStatusGradientBrush(indicatorColor);
                StatusDot.Fill = statusBrush;
                StatusIndicator.Background = statusBrush;
                StatusBarDot.Fill = new SolidColorBrush(indicatorColor);
                
                var fadeInStoryboard = new Storyboard();
                var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(250));
                Storyboard.SetTarget(fadeIn, StatusIndicator);
                Storyboard.SetTargetProperty(fadeIn, new PropertyPath(OpacityProperty));
                fadeInStoryboard.Children.Add(fadeIn);
                fadeInStoryboard.Begin();
            };
            statusStoryboard.Begin();
        }

        private Brush GetStatusGradientBrush(Color color)
        {
            if (color == Colors.LimeGreen || color == Colors.Green)
                return (Brush)this.FindResource("StatusGreenGradient");
            else if (color == Colors.Orange || color == Colors.Yellow)
                return (Brush)this.FindResource("StatusOrangeGradient");
            else if (color == Colors.Red)
                return (Brush)this.FindResource("StatusRedGradient");
            else
                return new SolidColorBrush(color);
        }

        private void PlayErrorFeedback()
        {
            try
            {
                System.Media.SystemSounds.Hand.Play();
            }
            catch { }
        }

        private string? GetDllPath()
        {
            try
            {
                Console.WriteLine("=== DLL Search Debug ===");
                
                Console.WriteLine("Checking embedded resource...");
                string? embeddedPath = ExtractEmbeddedDll();
                if (!string.IsNullOrEmpty(embeddedPath))
                {
                    Console.WriteLine($"Found embedded DLL at: {embeddedPath}");
                    return embeddedPath;
                }
                Console.WriteLine("No embedded DLL found.");

                string relativePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "loader.dll");
                Console.WriteLine($"Checking relative path: {relativePath}");
                if (File.Exists(relativePath))
                {
                    Console.WriteLine("Found relative DLL.");
                    return relativePath;
                }

                string[] commonPaths = {
                    @".\dlls\loader.dll",
                    @".\resources\loader.dll",
                    @".\Resources\loader.dll",
                    @"C:\CS2Loader\loader.dll"
                };

                Console.WriteLine("Checking common paths...");
                foreach (string path in commonPaths)
                {
                    Console.WriteLine($"  Checking: {Path.GetFullPath(path)}");
                    if (File.Exists(path))
                    {
                        Console.WriteLine($"  Found: {path}");
                        return path;
                    }
                }

                Console.WriteLine("No DLL found in any location.");
                return null;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error in GetDllPath: {ex.Message}");
                return null;
            }
        }

        private string? ExtractEmbeddedDll()
        {
            try
            {
                var assembly = System.Reflection.Assembly.GetExecutingAssembly();
                Console.WriteLine($"Assembly: {assembly.FullName}");
                
                string[] resourceNames = assembly.GetManifestResourceNames();
                Console.WriteLine("Available embedded resources:");
                foreach (string name in resourceNames)
                {
                    Console.WriteLine($"  - {name}");
                }

                string correctResourceName = "Loader.Resources.loader.dll";
                
                Console.WriteLine($"Using correct resource name: {correctResourceName}");
                using (Stream? stream = assembly.GetManifestResourceStream(correctResourceName))
                {
                    if (stream != null)
                    {
                        Console.WriteLine($"Found embedded resource: {correctResourceName}");
                        string tempPath = IOPath.Combine(IOPath.GetTempPath(), $"cs2_loader_{Guid.NewGuid().ToString("N")[..8]}.dll");
                        Console.WriteLine($"Extracting to: {tempPath}");
                        
                        using (FileStream fileStream = File.Create(tempPath))
                        {
                            stream.CopyTo(fileStream);
                        }
                        
                        Console.WriteLine($"Extracted {new FileInfo(tempPath).Length} bytes");
                        return tempPath;
                    }
                    else
                    {
                        Console.WriteLine("Embedded resource stream is null");
                    }
                }

                Console.WriteLine("No embedded DLL resource found.");
                return null;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error extracting embedded DLL: {ex.Message}");
                Console.WriteLine($"Stack trace: {ex.StackTrace}");
                return null;
            }
        }

        // Event handlers
        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                this.DragMove();
            }
        }

        private void MinimizeButton_Click(object sender, RoutedEventArgs e)
        {
            var minimizeStoryboard = new Storyboard();
            var minimizeAnimation = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(300))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };
            
            Storyboard.SetTarget(minimizeAnimation, this);
            Storyboard.SetTargetProperty(minimizeAnimation, new PropertyPath(OpacityProperty));
            minimizeStoryboard.Children.Add(minimizeAnimation);
            
            minimizeStoryboard.Completed += (s, args) => this.WindowState = WindowState.Minimized;
            minimizeStoryboard.Begin();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            var closeStoryboard = new Storyboard();
            
            var fadeAnimation = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(500))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };
            
            var scaleAnimation = new DoubleAnimation(1, 0.8, TimeSpan.FromMilliseconds(500))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };
            
            Storyboard.SetTarget(fadeAnimation, this);
            Storyboard.SetTargetProperty(fadeAnimation, new PropertyPath(OpacityProperty));
            
            Storyboard.SetTarget(scaleAnimation, CardScaleTransform);
            Storyboard.SetTargetProperty(scaleAnimation, new PropertyPath(ScaleTransform.ScaleXProperty));
            
            var scaleAnimationY = scaleAnimation.Clone();
            Storyboard.SetTarget(scaleAnimationY, CardScaleTransform);
            Storyboard.SetTargetProperty(scaleAnimationY, new PropertyPath(ScaleTransform.ScaleYProperty));
            
            closeStoryboard.Children.Add(fadeAnimation);
            closeStoryboard.Children.Add(scaleAnimation);
            closeStoryboard.Children.Add(scaleAnimationY);
            
            closeStoryboard.Completed += (s, args) => this.Close();
            closeStoryboard.Begin();
        }

        private void GameCard_MouseEnter(object sender, MouseEventArgs e)
        {
            if (_isLoading) return;

            var hoverStoryboard = new Storyboard();
            
            var scaleAnimation = new DoubleAnimation
            {
                To = 1.03,
                Duration = TimeSpan.FromMilliseconds(300),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };

            var scaleAnimationY = scaleAnimation.Clone();
            
            Storyboard.SetTarget(scaleAnimation, CardScaleTransform);
            Storyboard.SetTargetProperty(scaleAnimation, new PropertyPath(ScaleTransform.ScaleXProperty));
            
            Storyboard.SetTarget(scaleAnimationY, CardScaleTransform);
            Storyboard.SetTargetProperty(scaleAnimationY, new PropertyPath(ScaleTransform.ScaleYProperty));
            
            hoverStoryboard.Children.Add(scaleAnimation);
            hoverStoryboard.Children.Add(scaleAnimationY);
            hoverStoryboard.Begin();
        }

        private void GameCard_MouseLeave(object sender, MouseEventArgs e)
        {
            if (_isLoading) return;

            var leaveStoryboard = new Storyboard();
            
            var scaleAnimation = new DoubleAnimation
            {
                To = 1.0,
                Duration = TimeSpan.FromMilliseconds(300),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };

            var scaleAnimationY = scaleAnimation.Clone();
            
            Storyboard.SetTarget(scaleAnimation, CardScaleTransform);
            Storyboard.SetTargetProperty(scaleAnimation, new PropertyPath(ScaleTransform.ScaleXProperty));
            
            Storyboard.SetTarget(scaleAnimationY, CardScaleTransform);
            Storyboard.SetTargetProperty(scaleAnimationY, new PropertyPath(ScaleTransform.ScaleYProperty));
            
            leaveStoryboard.Children.Add(scaleAnimation);
            leaveStoryboard.Children.Add(scaleAnimationY);
            leaveStoryboard.Begin();
        }

        private async void LoadButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isLoading) return;
            await PerformLoading();
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            _statusDotTimer?.Stop();
            _processWatchTimer?.Stop();
            _subscriptionCheckTimer?.Stop();
            base.OnClosing(e);
        }

        protected override void OnStateChanged(EventArgs e)
        {
            if (WindowState == WindowState.Minimized)
            {
                this.Opacity = 1;
            }
            base.OnStateChanged(e);
        }
    }
}