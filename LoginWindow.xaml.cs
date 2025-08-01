using System;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Text;
using System.Diagnostics;
using System.Reflection;
using PremiumLoader.Integration;
using PremiumLoader.Api;

namespace PremiumLoader
{
    public partial class LoginWindow : Window
    {
        private readonly WebApiClient _apiClient;
        private readonly SubscriptionChecker _subscriptionChecker;
        private readonly string _autoLoginFilePath;
        private string _currentHwid;
        private bool _isAuthenticating = false;

        public LoginWindow(WebApiClient apiClient, SubscriptionChecker subscriptionChecker)
        {
            InitializeComponent();
            
            _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
            _subscriptionChecker = subscriptionChecker ?? throw new ArgumentNullException(nameof(subscriptionChecker));
            
            // Get the executable name without extension for the auto-login file
            string exeName = Path.GetFileNameWithoutExtension(Assembly.GetExecutingAssembly().Location);
            _autoLoginFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, $"{exeName}.dat");
            
            InitializeLoginWindow();
        }

        private async void InitializeLoginWindow()
        {
            try
            {
                // Get hardware ID
                _currentHwid = await _subscriptionChecker.GetHardwareIdAsync();
                Console.WriteLine($"Hardware ID: {_currentHwid}");
                
                // Animate window entry
                AnimateWindowEntry();
                
                // Check for existing subscription first
                await CheckAutoLogin();
                
                // Focus on username field
                UsernameTextBox.Focus();
            }
            catch (Exception ex)
            {
                ShowStatusMessage($"Initialization error: {ex.Message}", Colors.Red);
                Console.WriteLine($"Login window initialization error: {ex.Message}");
            }
        }

        private async Task CheckAutoLogin()
        {
            try
            {
                if (File.Exists(_autoLoginFilePath))
                {
                    Console.WriteLine($"Auto-login file found: {_autoLoginFilePath}");
                    
                    string encryptedData = await File.ReadAllTextAsync(_autoLoginFilePath);
                    string decryptedCredentials = DecryptString(encryptedData);
                    
                    if (!string.IsNullOrEmpty(decryptedCredentials))
                    {
                        var parts = decryptedCredentials.Split('|');
                        if (parts.Length == 2)
                        {
                            string savedUsername = parts[0];
                            string savedPassword = parts[1];
                            
                            Console.WriteLine("Auto-login credentials found, attempting login...");
                            
                            // Show auto-login indicator
                            AutoLoginIndicator.Visibility = Visibility.Visible;
                            AutoLoginText.Text = $"Auto-login as {savedUsername}";
                            
                            // Auto-fill fields
                            UsernameTextBox.Text = savedUsername;
                            PasswordBox.Password = new string('•', savedPassword.Length);
                            
                            // Auto-login after a short delay
                            await Task.Delay(1500);
                            await PerformLogin(savedUsername, savedPassword, false);
                            return;
                        }
                    }
                    
                    // Invalid auto-login file, delete it
                    Console.WriteLine("Invalid auto-login file, deleting...");
                    File.Delete(_autoLoginFilePath);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Auto-login check failed: {ex.Message}");
                // Delete corrupted auto-login file
                try
                {
                    if (File.Exists(_autoLoginFilePath))
                        File.Delete(_autoLoginFilePath);
                }
                catch { }
            }
        }

        private async void LoginButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isAuthenticating) return;
            
            string username = UsernameTextBox.Text.Trim();
            string password = PasswordBox.Password;
            
            if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
            {
                ShowStatusMessage("Please enter both username and password.", Colors.Orange);
                return;
            }
            
            await PerformLogin(username, password, true);
        }

        private async Task PerformLogin(string username, string password, bool saveCredentials)
        {
            _isAuthenticating = true;
            
            try
            {
                LoginButton.IsEnabled = false;
                LoginButton.Content = "AUTHENTICATING...";
                ShowStatusMessage("Verifying credentials...", Colors.CornflowerBlue);
                
                // Attempt web authentication
                var loginResult = await _apiClient.LoginAsync(username, password, _currentHwid);
                
                if (loginResult.IsSuccess)
                {
                    ShowStatusMessage("Authentication successful!", Colors.LimeGreen);
                    Console.WriteLine($"Login successful for user: {username}");
                    
                    // Check subscription status
                    var subscriptionStatus = await _subscriptionChecker.CheckSubscriptionAsync();
                    
                    if (subscriptionStatus.IsActive)
                    {
                        Console.WriteLine($"Active subscription found: {subscriptionStatus.ProductName}");
                        Console.WriteLine($"Expires: {subscriptionStatus.ExpiresAt} ({subscriptionStatus.DaysRemaining} days remaining)");
                        
                        // Save credentials if requested
                        if (saveCredentials)
                        {
                            await SaveAutoLoginCredentials(username, password);
                        }
                        
                        await AnimateSuccessAndClose();
                    }
                    else
                    {
                        // No subscription found
                        ShowStatusMessage("No active subscription found.", Colors.Red);
                        Console.WriteLine($"No subscription found for user: {username}");
                        
                        var result = MessageBox.Show(
                            "Login successful, but no active subscription found.\n\nPlease contact support or purchase a subscription to continue.",
                            "No Subscription",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                        
                        ResetLoginUI();
                    }
                }
                else
                {
                    ShowStatusMessage($"Login failed: {loginResult.ErrorMessage}", Colors.Red);
                    Console.WriteLine($"Login failed: {loginResult.ErrorMessage}");
                    
                    AnimateLoginFailure();
                    ResetLoginUI();
                }
            }
            catch (Exception ex)
            {
                ShowStatusMessage($"Authentication error: {ex.Message}", Colors.Red);
                Console.WriteLine($"Login error: {ex.Message}");
                ResetLoginUI();
            }
        }

        private void ResetLoginUI()
        {
            LoginButton.IsEnabled = true;
            LoginButton.Content = "SIGN IN";
            _isAuthenticating = false;
        }

        private async Task SaveAutoLoginCredentials(string username, string password)
        {
            try
            {
                string credentialsData = $"{username}|{password}";
                string encryptedData = EncryptString(credentialsData);
                
                await File.WriteAllTextAsync(_autoLoginFilePath, encryptedData);
                Console.WriteLine($"Auto-login credentials saved to: {_autoLoginFilePath}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Failed to save auto-login credentials: {ex.Message}");
            }
        }

        private string EncryptString(string plainText)
        {
            try
            {
                // Simple encryption using machine-specific entropy
                byte[] plainBytes = Encoding.UTF8.GetBytes(plainText);
                byte[] encryptedBytes = ProtectedData.Protect(plainBytes, null, DataProtectionScope.CurrentUser);
                return Convert.ToBase64String(encryptedBytes);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Encryption failed: {ex.Message}");
                return string.Empty;
            }
        }

        private string DecryptString(string encryptedText)
        {
            try
            {
                byte[] encryptedBytes = Convert.FromBase64String(encryptedText);
                byte[] decryptedBytes = ProtectedData.Unprotect(encryptedBytes, null, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(decryptedBytes);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Decryption failed: {ex.Message}");
                return string.Empty;
            }
        }

        private async Task AnimateSuccessAndClose()
        {
            // Success animation - just fade and close since Windows don't support scaling
            ShowStatusMessage("Login successful! Opening loader...", Colors.LimeGreen);
            
            await Task.Delay(800);
            
            // Fade out and close
            var fadeOutStoryboard = new Storyboard();
            var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(500));
            
            Storyboard.SetTarget(fadeOut, this);
            Storyboard.SetTargetProperty(fadeOut, new PropertyPath(OpacityProperty));
            
            fadeOutStoryboard.Children.Add(fadeOut);
            
            fadeOutStoryboard.Completed += (s, e) => OnLoginSuccess();
            fadeOutStoryboard.Begin();
        }

        private void AnimateLoginFailure()
        {
            // Simplified shake animation using window position
            var originalLeft = this.Left;
            var shakeStoryboard = new Storyboard();
            
            var shakeAnimation = new DoubleAnimationUsingKeyFrames();
            shakeAnimation.KeyFrames.Add(new LinearDoubleKeyFrame(originalLeft, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(0))));
            shakeAnimation.KeyFrames.Add(new LinearDoubleKeyFrame(originalLeft - 8, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(100))));
            shakeAnimation.KeyFrames.Add(new LinearDoubleKeyFrame(originalLeft + 8, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200))));
            shakeAnimation.KeyFrames.Add(new LinearDoubleKeyFrame(originalLeft - 6, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(300))));
            shakeAnimation.KeyFrames.Add(new LinearDoubleKeyFrame(originalLeft + 6, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(400))));
            shakeAnimation.KeyFrames.Add(new LinearDoubleKeyFrame(originalLeft, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(500))));
            
            Storyboard.SetTarget(shakeAnimation, this);
            Storyboard.SetTargetProperty(shakeAnimation, new PropertyPath(LeftProperty));
            
            shakeStoryboard.Children.Add(shakeAnimation);
            shakeStoryboard.Begin();
        }

        private void ShowStatusMessage(string message, Color color)
        {
            StatusMessage.Text = message;
            StatusMessage.Foreground = new SolidColorBrush(color);
            StatusMessage.Visibility = Visibility.Visible;
            
            // Fade in animation
            StatusMessage.Opacity = 0;
            var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300));
            StatusMessage.BeginAnimation(OpacityProperty, fadeIn);
        }

        private void OnLoginSuccess()
        {
            try
            {
                Console.WriteLine("Login successful, opening main loader...");
                
                // Create and show the main window
                var mainWindow = new MainWindow();
                
                // Hide this login window
                this.Hide();
                
                // Show the main window
                mainWindow.Show();
                
                // Close the login window
                this.Close();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error opening main window: {ex.Message}");
                MessageBox.Show($"Error opening loader: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void AnimateWindowEntry()
        {
            this.Opacity = 0;
            
            var storyboard = new Storyboard();
            
            // Fade in animation only (Windows don't support RenderTransform)
            var fadeAnimation = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(800))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(fadeAnimation, this);
            Storyboard.SetTargetProperty(fadeAnimation, new PropertyPath(OpacityProperty));
            
            storyboard.Children.Add(fadeAnimation);
            storyboard.Begin();
        }

        private void InputField_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && !_isAuthenticating)
            {
                if (sender == UsernameTextBox && string.IsNullOrEmpty(UsernameTextBox.Text.Trim()))
                {
                    return; // Don't proceed if username is empty
                }
                
                if (sender == UsernameTextBox)
                {
                    PasswordBox.Focus();
                }
                else if (sender == PasswordBox)
                {
                    LoginButton_Click(LoginButton, new RoutedEventArgs());
                }
            }
        }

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
            
            var fadeAnimation = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(400))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };
            
            Storyboard.SetTarget(fadeAnimation, this);
            Storyboard.SetTargetProperty(fadeAnimation, new PropertyPath(OpacityProperty));
            
            closeStoryboard.Children.Add(fadeAnimation);
            
            closeStoryboard.Completed += (s, args) => Application.Current.Shutdown();
            closeStoryboard.Begin();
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