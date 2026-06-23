using ShapeAnimator.Model;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ShapeAnimator
{
    public partial class MainWindow : Window
    {
        GameModel Model = new GameModel();

        // Two timers: one for shape/game movement, one for bullets so bullets
        // can move smoothly without being tied to the (slower) shape step rate.
        DispatcherTimer gameTimer;
        DispatcherTimer bulletTimer;

        MediaPlayer explosionSound = new MediaPlayer();
        bool soundReady = false;

        Random rand = new Random();

        // ----- Gun / tank state -----
        double gunX;
        double gunWidth = 40;
        double gunHeight = 12;
        double gunAngle = -90; // pointing straight up

        // ----- Fire mode -----
        // Rifle = one bullet per Shoot/Space press.
        // Machine gun = holding Space (or the Shoot button) fires continuously.
        bool machineGunMode = false;
        bool spaceHeld = false;
        int ticksSinceLastShot = 0;
        const int MachineGunFireEveryNTicks = 3;

        // ----- Game state -----
        int score = 0;
        int level = 1;
        int lives = 3;
        bool gameOver = false;
        bool gameStarted = false;

        // After taking a hit, the player is briefly immune so a single
        // overlapping shape can't drain multiple lives across consecutive ticks.
        int invulnerableTicks = 0;
        const int InvulnerabilityDurationTicks = 25; // ~1 second at 40ms/tick

        // Reserve a safe vertical strip at the bottom of the canvas for the gun.
        // Shapes bounce before entering this strip instead of passing through it.
        const double GunZoneHeight = 40;

        bool moveLeft = false;
        bool moveRight = false;

        string currentShapeType = "Circle";

        // Two-click shape drawing (click 1 = anchor point, click 2 = size)
        double x1, y1, x2, y2;
        bool isFirstClick = true;

        public MainWindow()
        {
            InitializeComponent();

            gameTimer = new DispatcherTimer();
            gameTimer.Interval = TimeSpan.FromMilliseconds(40);
            gameTimer.Tick += GameTimer_Tick;

            bulletTimer = new DispatcherTimer();
            bulletTimer.Interval = TimeSpan.FromMilliseconds(20);
            bulletTimer.Tick += BulletTimer_Tick;

            // Load the explosion sound if it exists. Missing audio should
            // never crash the game, so this is wrapped defensively.
            // MediaPlayer.Open() does NOT throw if the file is missing - it loads
            // asynchronously and fails silently. MediaOpened/MediaFailed are the
            // correct way to know whether the sound actually loaded.
            explosionSound.MediaOpened += (s, args) => { soundReady = true; };
            explosionSound.MediaFailed += (s, args) => { soundReady = false; };

            try
            {
                explosionSound.Open(new Uri("Sounds/explosion.mp3", UriKind.Relative));
            }
            catch
            {
                soundReady = false;
            }

            this.KeyDown += MainWindow_KeyDown;
            this.KeyUp += MainWindow_KeyUp;
        }

        // ===================== Timers =====================

        private void GameTimer_Tick(object sender, EventArgs e)
        {
            Step();
        }

        private void BulletTimer_Tick(object sender, EventArgs e)
        {
            MoveBullets();
            HandleBulletCollisions();
            UpdateExplosions();

            // Machine gun: keep firing every few ticks while space is held.
            if (machineGunMode && spaceHeld && !gameOver)
            {
                ticksSinceLastShot++;
                if (ticksSinceLastShot >= MachineGunFireEveryNTicks)
                {
                    Shoot();
                    ticksSinceLastShot = 0;
                }
            }

            Render();
        }

        // ===================== Button handlers =====================

        private void PlayButton_Click(object sender, RoutedEventArgs e)
        {
            if (gameOver) return;

            if (!gameStarted)
            {
                gameStarted = true;
                SpawnWave(); // give the player something to shoot at on level 1
            }

            gameTimer.Start();
            bulletTimer.Start();
            ShapeCanvas.Focus();
        }

        private void StopButton_Click(object sender, RoutedEventArgs e)
        {
            gameTimer.Stop();
            bulletTimer.Stop();
        }

        private void StepButton_Click(object sender, RoutedEventArgs e)
        {
            Step();
        }

        private void ShootButton_Click(object sender, RoutedEventArgs e)
        {
            Shoot();
        }

        private void RotateLeftButton_Click(object sender, RoutedEventArgs e)
        {
            gunAngle -= 10;
            Render();
        }

        private void RotateRightButton_Click(object sender, RoutedEventArgs e)
        {
            gunAngle += 10;
            Render();
        }

        private void FireModeButton_Click(object sender, RoutedEventArgs e)
        {
            machineGunMode = !machineGunMode;
            FireModeButton.Content = machineGunMode ? "Machine Gun" : "Rifle (1 shot)";
        }

        private void CircleButton_Click(object sender, RoutedEventArgs e)
        {
            currentShapeType = "Circle";
        }

        private void RectangleButton_Click(object sender, RoutedEventArgs e)
        {
            currentShapeType = "Rectangle";
        }

        private void TriangleButton_Click(object sender, RoutedEventArgs e)
        {
            currentShapeType = "Triangle";
        }

        // ===================== Keyboard =====================

        private void MainWindow_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.A)
                moveLeft = true;

            if (e.Key == Key.D)
                moveRight = true;

            // Steer the gun clockwise / counter-clockwise
            if (e.Key == Key.Left)
                gunAngle -= 5;

            if (e.Key == Key.Right)
                gunAngle += 5;

            if (e.Key == Key.Space)
            {
                if (!spaceHeld)
                {
                    // Always fire immediately on the initial press,
                    // whether in rifle or machine-gun mode.
                    Shoot();
                    ticksSinceLastShot = 0;
                }
                spaceHeld = true;
            }
        }

        private void MainWindow_KeyUp(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.A)
                moveLeft = false;

            if (e.Key == Key.D)
                moveRight = false;

            if (e.Key == Key.Space)
                spaceHeld = false;
        }

        // ===================== Shooting =====================

        private void Shoot()
        {
            if (gameOver) return;

            double centerX = gunX + gunWidth / 2;
            double centerY = ShapeCanvas.ActualHeight - 20;

            double radians = gunAngle * Math.PI / 180.0;

            double dx = 15 * Math.Cos(radians);
            double dy = 15 * Math.Sin(radians);

            Bullet bullet = new Bullet(centerX, centerY, dx, dy);
            Model.Bullets.Add(bullet);
        }

        // ===================== Canvas events =====================

        private void ShapeCanvas_Loaded(object sender, RoutedEventArgs e)
        {
            gunX = ShapeCanvas.ActualWidth / 2;
        }

        private void ShapeCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
        {

        }

        private void ShapeCanvas_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (isFirstClick)
            {
                x1 = e.GetPosition(ShapeCanvas).X;
                y1 = e.GetPosition(ShapeCanvas).Y;
            }
            else
            {
                x2 = e.GetPosition(ShapeCanvas).X;
                y2 = e.GetPosition(ShapeCanvas).Y;

                if (currentShapeType == "Circle")
                {
                    double radius = Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1));

                    Circle c = new Circle(x1, y1, radius);
                    c.XDirection = rand.Next(2) == 0 ? -1 : 1;
                    c.YDirection = rand.Next(2) == 0 ? -1 : 1;

                    Model.Circles.Add(c);
                }
                else if (currentShapeType == "Rectangle")
                {
                    ShapeAnimator.Model.Rectangle r = new ShapeAnimator.Model.Rectangle(
                        Math.Min(x1, x2),
                        Math.Min(y1, y2),
                        Math.Abs(x2 - x1),
                        Math.Abs(y2 - y1));

                    r.XDirection = rand.Next(2) == 0 ? -1 : 1;
                    r.YDirection = rand.Next(2) == 0 ? -1 : 1;

                    Model.Rectangles.Add(r);
                }
                else // Triangle
                {
                    double size = Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1));

                    Triangle t = new Triangle(x1, y1, size);
                    t.XDirection = rand.Next(2) == 0 ? -1 : 1;
                    t.YDirection = rand.Next(2) == 0 ? -1 : 1;

                    Model.Triangles.Add(t);
                }

                Render();
            }

            isFirstClick = !isFirstClick;
        }

        private void ShapeCanvas_MouseMove(object sender, MouseEventArgs e)
        {

        }

        // ===================== Game step (shape movement) =====================

        private void Step()
        {
            if (gameOver) return;

            // Tank movement: A/D drag the gun left/right along the bottom
            if (moveLeft)
            {
                gunX -= 8;
                if (gunX < 0)
                    gunX = 0;
            }

            if (moveRight)
            {
                gunX += 8;
                if (gunX + gunWidth > ShapeCanvas.ActualWidth)
                    gunX = ShapeCanvas.ActualWidth - gunWidth;
            }

            MoveCircles();
            MoveRectangles();
            MoveTriangles();

            BounceCircles();

            if (invulnerableTicks > 0)
                invulnerableTicks--;
            else
                CheckPlayerCollision();

            if (!gameOver && gameStarted && AllShapesCleared())
            {
                NextLevel();
            }

            Render();
        }

        private void MoveCircles()
        {
            foreach (Circle c in Model.Circles)
            {
                c.X += c.XDirection * 5;
                c.Y += c.YDirection * 5;

                if (c.X + c.Radius > ShapeCanvas.ActualWidth || c.X - c.Radius < 0)
                {
                    c.XDirection *= -1;
                }

                if (c.Y + c.Radius > ShapeCanvas.ActualHeight - GunZoneHeight || c.Y - c.Radius < 0)
                {
                    c.YDirection *= -1;
                }
            }
        }

        private void MoveRectangles()
        {
            foreach (ShapeAnimator.Model.Rectangle r in Model.Rectangles)
            {
                r.X += r.XDirection * 5;
                r.Y += r.YDirection * 5;

                if (r.X < 0 || r.X + r.Width > ShapeCanvas.ActualWidth)
                {
                    r.XDirection *= -1;
                }

                if (r.Y < 0 || r.Y + r.Height > ShapeCanvas.ActualHeight - GunZoneHeight)
                {
                    r.YDirection *= -1;
                }
            }
        }

        private void MoveTriangles()
        {
            foreach (Triangle t in Model.Triangles)
            {
                t.X += t.XDirection * 5;
                t.Y += t.YDirection * 5;

                if (t.X < 0 || t.X + t.Size > ShapeCanvas.ActualWidth)
                {
                    t.XDirection *= -1;
                }

                if (t.Y < 0 || t.Y + t.Size > ShapeCanvas.ActualHeight - GunZoneHeight)
                {
                    t.YDirection *= -1;
                }
            }
        }

        // Circle-vs-circle elastic-ish bounce: when two circles overlap, swap
        // their direction vectors so they appear to bounce off each other.
        private void BounceCircles()
        {
            for (int i = 0; i < Model.Circles.Count; i++)
            {
                for (int j = i + 1; j < Model.Circles.Count; j++)
                {
                    Circle c1 = Model.Circles[i];
                    Circle c2 = Model.Circles[j];

                    double dx = c1.X - c2.X;
                    double dy = c1.Y - c2.Y;

                    double distance = Math.Sqrt(dx * dx + dy * dy);

                    if (distance < c1.Radius + c2.Radius)
                    {
                        int tempX = c1.XDirection;
                        int tempY = c1.YDirection;

                        c1.XDirection = c2.XDirection;
                        c1.YDirection = c2.YDirection;

                        c2.XDirection = tempX;
                        c2.YDirection = tempY;
                    }
                }
            }
        }

        private bool AllShapesCleared()
        {
            return Model.Circles.Count == 0 &&
                   Model.Rectangles.Count == 0 &&
                   Model.Triangles.Count == 0;
        }

        private void NextLevel()
        {
            level++;
            SpawnWave();
        }

        private void SpawnWave()
        {
            // Spawn a few circles, scaled with level, to keep the game going.
            // (Players can still draw their own shapes too.)
            int spawnCount = 2 + level;

            double maxX = Math.Max(60, ShapeCanvas.ActualWidth - 50);
            double maxY = Math.Max(60, ShapeCanvas.ActualHeight - GunZoneHeight - 80);

            for (int i = 0; i < spawnCount; i++)
            {
                int radius = 20 + rand.Next(0, 15); // VERSION-CHECK-A: must be 20-34

                Circle c = new Circle(
                    rand.Next(50, (int)maxX),
                    rand.Next(50, (int)maxY),
                    radius);

                c.XDirection = rand.Next(2) == 0 ? -1 : 1;
                c.YDirection = rand.Next(2) == 0 ? -1 : 1;

                Model.Circles.Add(c);
            }
        }

        // ===================== Bullets =====================

        private void MoveBullets()
        {
            foreach (Bullet b in Model.Bullets)
            {
                b.X += b.DX;
                b.Y += b.DY;
            }
        }

        private void HandleBulletCollisions()
        {
            for (int i = Model.Bullets.Count - 1; i >= 0; i--)
            {
                Bullet b = Model.Bullets[i];
                bool bulletDestroyed = false;

                // ----- Circle collision -----
                for (int j = Model.Circles.Count - 1; j >= 0 && !bulletDestroyed; j--)
                {
                    Circle c = Model.Circles[j];

                    double distance = Math.Sqrt((b.X - c.X) * (b.X - c.X) + (b.Y - c.Y) * (b.Y - c.Y));

                    if (distance <= c.Radius)
                    {
                        c.Health--;

                        if (c.Health <= 0)
                        {
                            score += 10;
                            SpawnExplosion(c.X, c.Y);
                            Model.Circles.RemoveAt(j);
                        }

                        Model.Bullets.RemoveAt(i);
                        bulletDestroyed = true;
                    }
                }

                // ----- Rectangle collision -----
                for (int j = Model.Rectangles.Count - 1; j >= 0 && !bulletDestroyed; j--)
                {
                    ShapeAnimator.Model.Rectangle r = Model.Rectangles[j];

                    if (b.X >= r.X && b.X <= r.X + r.Width &&
                        b.Y >= r.Y && b.Y <= r.Y + r.Height)
                    {
                        r.Health--;

                        if (r.Health <= 0)
                        {
                            score += 15;
                            SpawnExplosion(r.X + r.Width / 2, r.Y + r.Height / 2);
                            Model.Rectangles.RemoveAt(j);
                        }

                        Model.Bullets.RemoveAt(i);
                        bulletDestroyed = true;
                    }
                }

                // ----- Triangle collision -----
                for (int j = Model.Triangles.Count - 1; j >= 0 && !bulletDestroyed; j--)
                {
                    Triangle t = Model.Triangles[j];

                    if (b.X >= t.X && b.X <= t.X + t.Size &&
                        b.Y >= t.Y && b.Y <= t.Y + t.Size)
                    {
                        t.Health--;

                        if (t.Health <= 0)
                        {
                            score += 20;
                            SpawnExplosion(t.X + t.Size / 2, t.Y + t.Size / 2);
                            Model.Triangles.RemoveAt(j);
                        }

                        Model.Bullets.RemoveAt(i);
                        bulletDestroyed = true;
                    }
                }

                // ----- Off-screen cleanup -----
                if (!bulletDestroyed && i < Model.Bullets.Count)
                {
                    if (b.X < 0 || b.X > ShapeCanvas.ActualWidth ||
                        b.Y < 0 || b.Y > ShapeCanvas.ActualHeight)
                    {
                        Model.Bullets.RemoveAt(i);
                    }
                }
            }
        }

        private void SpawnExplosion(double x, double y)
        {
            Model.Explosions.Add(new Explosion(x, y));

            if (soundReady)
            {
                try
                {
                    explosionSound.Position = TimeSpan.Zero;
                    explosionSound.Play();
                }
                catch
                {
                    // Ignore playback errors so a bad audio device never crashes the game.
                }
            }
        }

        private void UpdateExplosions()
        {
            for (int i = Model.Explosions.Count - 1; i >= 0; i--)
            {
                Model.Explosions[i].Radius += 3;
                Model.Explosions[i].Life--;

                if (Model.Explosions[i].Life <= 0)
                {
                    Model.Explosions.RemoveAt(i);
                }
            }
        }

        // ===================== Player / gun damage =====================

        // Bonus rule: if any shape touches the gun's position, the player loses a life.
        private void CheckPlayerCollision()
        {
            double gunCenterX = gunX + gunWidth / 2;
            double gunCenterY = ShapeCanvas.ActualHeight - 20;

            bool hit = false;

            foreach (Circle c in Model.Circles)
            {
                double dx = c.X - gunCenterX;
                double dy = c.Y - gunCenterY;
                double distance = Math.Sqrt(dx * dx + dy * dy);

                if (distance < c.Radius + gunWidth / 2)
                {
                    hit = true;
                    break;
                }
            }

            if (!hit)
            {
                foreach (ShapeAnimator.Model.Rectangle r in Model.Rectangles)
                {
                    if (gunCenterX >= r.X - gunWidth / 2 && gunCenterX <= r.X + r.Width + gunWidth / 2 &&
                        gunCenterY >= r.Y - gunHeight && gunCenterY <= r.Y + r.Height + gunHeight)
                    {
                        hit = true;
                        break;
                    }
                }
            }

            if (!hit)
            {
                foreach (Triangle t in Model.Triangles)
                {
                    if (gunCenterX >= t.X - gunWidth / 2 && gunCenterX <= t.X + t.Size + gunWidth / 2 &&
                        gunCenterY >= t.Y - gunHeight && gunCenterY <= t.Y + t.Size + gunHeight)
                    {
                        hit = true;
                        break;
                    }
                }
            }

            if (hit)
            {
                lives--;
                invulnerableTicks = InvulnerabilityDurationTicks;

                // Give the player a brief breather: nudge the gun back to center
                // so the same shape doesn't repeatedly chip away all lives in one tick.
                gunX = ShapeCanvas.ActualWidth / 2;

                if (lives <= 0)
                {
                    GameOver();
                }
            }
        }

        private void GameOver()
        {
            gameOver = true;
            gameTimer.Stop();
            bulletTimer.Stop();

            MessageBoxResult result = MessageBox.Show(
                $"Game Over!\nFinal Score: {score}\nLevel reached: {level}\n\nPlay again?",
                "Game Over",
                MessageBoxButton.YesNo);

            if (result == MessageBoxResult.Yes)
            {
                ResetGame();
            }
        }

        private void ResetGame()
        {
            Model.Circles.Clear();
            Model.Rectangles.Clear();
            Model.Triangles.Clear();
            Model.Bullets.Clear();
            Model.Explosions.Clear();

            score = 0;
            level = 1;
            lives = 3;
            gameOver = false;
            gameStarted = false;
            invulnerableTicks = 0;
            gunAngle = -90;
            gunX = ShapeCanvas.ActualWidth / 2;
            moveLeft = false;
            moveRight = false;
            spaceHeld = false;

            Render();
        }

        // ===================== Rendering =====================

        private void Render()
        {
            ShapeCanvas.Children.Clear();

            foreach (Circle c in Model.Circles)
                DrawCircle(c);

            foreach (ShapeAnimator.Model.Rectangle r in Model.Rectangles)
                DrawRectangle(r);

            foreach (Triangle t in Model.Triangles)
                DrawTriangle(t);

            foreach (Bullet b in Model.Bullets)
                DrawBullet(b);

            foreach (Explosion ex in Model.Explosions)
                DrawExplosion(ex);

            DrawGun();
            DrawScore();
        }

        private void DrawBullet(Bullet b)
        {
            Ellipse ell = new Ellipse();
            ell.Width = 6;
            ell.Height = 6;
            ell.Fill = Brushes.Yellow;

            ShapeCanvas.Children.Add(ell);
            Canvas.SetLeft(ell, b.X);
            Canvas.SetTop(ell, b.Y);
        }

        private void DrawCircle(Circle c)
        {
            Ellipse ell = new Ellipse();
            ell.Width = c.Radius * 2;
            ell.Height = c.Radius * 2;
            ell.Stroke = Brushes.Red;
            ell.StrokeThickness = 3;

            ShapeCanvas.Children.Add(ell);
            Canvas.SetLeft(ell, c.X - c.Radius);
            Canvas.SetTop(ell, c.Y - c.Radius);
        }

        private void DrawRectangle(ShapeAnimator.Model.Rectangle r)
        {
            System.Windows.Shapes.Rectangle rect = new System.Windows.Shapes.Rectangle();
            rect.Width = r.Width;
            rect.Height = r.Height;
            rect.Stroke = Brushes.Blue;
            rect.StrokeThickness = 3;

            ShapeCanvas.Children.Add(rect);
            Canvas.SetLeft(rect, r.X);
            Canvas.SetTop(rect, r.Y);
        }

        private void DrawTriangle(Triangle t)
        {
            Polygon p = new Polygon();
            p.Points.Add(new Point(t.X + t.Size / 2, t.Y));
            p.Points.Add(new Point(t.X, t.Y + t.Size));
            p.Points.Add(new Point(t.X + t.Size, t.Y + t.Size));
            p.Stroke = Brushes.Lime;
            p.StrokeThickness = 3;

            ShapeCanvas.Children.Add(p);
        }

        private void DrawExplosion(Explosion ex)
        {
            Ellipse ell = new Ellipse();
            ell.Width = ex.Radius * 2;
            ell.Height = ex.Radius * 2;
            ell.Fill = Brushes.OrangeRed;
            ell.Opacity = Math.Max(0.0, ex.Life / 12.0);

            ShapeCanvas.Children.Add(ell);
            Canvas.SetLeft(ell, ex.X - ex.Radius);
            Canvas.SetTop(ell, ex.Y - ex.Radius);
        }

        private void DrawGun()
        {
            double centerX = gunX + gunWidth / 2;
            double centerY = ShapeCanvas.ActualHeight - 20;

            // Faint line marking where shapes bounce back, so the danger
            // zone around the gun is visible during play/demo.
            Line zoneLine = new Line();
            zoneLine.X1 = 0;
            zoneLine.Y1 = ShapeCanvas.ActualHeight - GunZoneHeight;
            zoneLine.X2 = ShapeCanvas.ActualWidth;
            zoneLine.Y2 = ShapeCanvas.ActualHeight - GunZoneHeight;
            zoneLine.Stroke = Brushes.DimGray;
            zoneLine.StrokeThickness = 1;
            zoneLine.StrokeDashArray = new DoubleCollection { 4, 4 };
            ShapeCanvas.Children.Add(zoneLine);

            double radians = gunAngle * Math.PI / 180.0;

            double endX = centerX + 50 * Math.Cos(radians);
            double endY = centerY + 50 * Math.Sin(radians);

            // Tank base
            System.Windows.Shapes.Rectangle tank = new System.Windows.Shapes.Rectangle();
            tank.Width = gunWidth;
            tank.Height = gunHeight;
            tank.Fill = invulnerableTicks > 0 ? Brushes.OrangeRed : Brushes.Gray;
            ShapeCanvas.Children.Add(tank);
            Canvas.SetLeft(tank, gunX);
            Canvas.SetTop(tank, centerY - gunHeight / 2);

            // Barrel
            Line gun = new Line();
            gun.X1 = centerX;
            gun.Y1 = centerY;
            gun.X2 = endX;
            gun.Y2 = endY;
            gun.Stroke = Brushes.Cyan;
            gun.StrokeThickness = 6;

            ShapeCanvas.Children.Add(gun);
        }

        private void DrawScore()
        {
            // BUILD VERSION STAMP - if you don't see this exact text on screen,
            // you are NOT running the file we've been editing together.
            TextBlock version = new TextBlock();
            version.Text = "BUILD-CHECK-2026-06-17-v3";
            version.Foreground = Brushes.Magenta;
            version.FontSize = 22;
            version.FontWeight = FontWeights.Bold;
            ShapeCanvas.Children.Add(version);
            Canvas.SetLeft(version, 10);
            Canvas.SetTop(version, ShapeCanvas.ActualHeight - 40);

            TextBlock txt = new TextBlock();
            string status = invulnerableTicks > 0 ? "   [HIT! recovering]" : "";
            txt.Text = $"Score: {score}   Level: {level}   Lives: {lives}{status}";
            txt.Foreground = invulnerableTicks > 0 ? Brushes.OrangeRed : Brushes.White;
            txt.FontSize = 18;

            ShapeCanvas.Children.Add(txt);
            Canvas.SetLeft(txt, 10);
            Canvas.SetTop(txt, 10);

            // ---- TEMPORARY DEBUG READOUT ----
            // Shows live bullet count and each circle's health/position so we
            // can see exactly what the game thinks is happening. Safe to
            // delete once the explosion issue is solved.
            TextBlock debug = new TextBlock();
            string circleInfo = "";
            int idx = 0;
            foreach (Circle c in Model.Circles)
            {
                circleInfo += $"  C{idx}: HP={c.Health} X={c.X:F0} Y={c.Y:F0} R={c.Radius:F0}\n";
                idx++;
            }
            debug.Text = $"DEBUG  Bullets: {Model.Bullets.Count}   SoundReady: {soundReady}\n{circleInfo}";
            debug.Foreground = Brushes.Yellow;
            debug.FontSize = 14;
            ShapeCanvas.Children.Add(debug);
            Canvas.SetLeft(debug, 10);
            Canvas.SetTop(debug, 40);
        }
    }
}
