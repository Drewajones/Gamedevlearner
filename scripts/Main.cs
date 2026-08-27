using Godot;
using System;
using System.Collections.Generic;

public partial class Main : Node2D
{
    // Tuning values live together so game feel can be changed without hunting through the loop.
    private const float ArenaPadding = 42f;
    private const float PlayerRadius = 18f;
    private const float PlayerSpeed = 280f;
    private const float FireInterval = 0.28f;
    private const float EnemySpeedPerKillTier = 12f;
    private const int KillsPerLevel = 10;

    // These lists are the current game state: every active enemy and projectile is stored here.
    private readonly List<Enemy> enemies = new();
    private readonly List<Projectile> projectiles = new();
    private readonly List<Rect2> mazeWalls = new();
    private readonly Random random = new();
    private Vector2 playerPosition;
    private float health = 100f;
    private float fireTimer;
    private float spawnTimer;
    private float elapsed;
    private int kills;
    private int level = 1;
    private bool gameOver;

    public override void _Ready()
    {
        // _Ready runs once after the scene has been created. It is a good place for setup.
        BuildMaze();
        playerPosition = FindSafeStartPosition(GetViewportRect().Size);
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        // _Process runs once per rendered frame. delta keeps movement consistent across frame rates.
        float frameTime = (float)delta;
        Vector2 viewport = GetViewportRect().Size;
        if (viewport.X <= ArenaPadding * 2f + PlayerRadius * 2f || viewport.Y <= ArenaPadding * 2f + PlayerRadius * 2f)
        {
            QueueRedraw();
            return;
        }

        if (gameOver)
        {
            if (Input.IsKeyPressed(Key.R))
                Restart();
            QueueRedraw();
            return;
        }

        // This is the primary gameplay loop: read input, update simulation, then draw the result.
        elapsed += frameTime;
        MovePlayer(frameTime);
        SpawnEnemies(frameTime);
        UpdateEnemies(frameTime);
        UpdateProjectiles(frameTime);
        TryFire(frameTime);
        QueueRedraw();
    }

    private void MovePlayer(float delta)
    {
        Vector2 direction = ReadKeyboardDirection();

        // Calculate a candidate position first, then accept it only if the player will not enter a wall.
        Vector2 desiredPosition = playerPosition + direction * PlayerSpeed * delta;
        if (!CollidesWithMaze(desiredPosition, PlayerRadius))
            playerPosition = desiredPosition;
        else
        {
            Vector2 horizontalPosition = new(desiredPosition.X, playerPosition.Y);
            Vector2 verticalPosition = new(playerPosition.X, desiredPosition.Y);
            if (!CollidesWithMaze(horizontalPosition, PlayerRadius))
                playerPosition.X = horizontalPosition.X;
            if (!CollidesWithMaze(verticalPosition, PlayerRadius))
                playerPosition.Y = verticalPosition.Y;
        }

        // Clamp the player to the outer arena boundary after maze collision handling.
        Vector2 viewport = GetViewportRect().Size;
        playerPosition.X = Mathf.Clamp(playerPosition.X, ArenaPadding + PlayerRadius, viewport.X - ArenaPadding - PlayerRadius);
        playerPosition.Y = Mathf.Clamp(playerPosition.Y, ArenaPadding + PlayerRadius, viewport.Y - ArenaPadding - PlayerRadius);
    }

    private static Vector2 ReadKeyboardDirection()
    {
        // Combining keys produces a direction. Normalized() prevents diagonal movement being faster.
        Vector2 direction = Vector2.Zero;
        if (Input.IsKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left))
            direction.X -= 1f;
        if (Input.IsKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right))
            direction.X += 1f;
        if (Input.IsKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up))
            direction.Y -= 1f;
        if (Input.IsKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down))
            direction.Y += 1f;
        return direction.Normalized();
    }

    private void SpawnEnemies(float delta)
    {
        // A timer counts down every frame. When it reaches zero, spawn one enemy and reset it.
        spawnTimer -= delta;
        if (spawnTimer > 0f)
            return;

        spawnTimer = Mathf.Max(0.35f, 1.4f - elapsed * 0.012f - (level - 1) * 0.08f);
        Vector2 viewport = GetViewportRect().Size;
        // Pick one of the four arena edges so enemies arrive from outside the play space.
        int edge = random.Next(4);
        Vector2 position = edge switch
        {
            0 => new Vector2(ArenaPadding, (float)random.NextDouble() * viewport.Y),
            1 => new Vector2(viewport.X - ArenaPadding, (float)random.NextDouble() * viewport.Y),
            2 => new Vector2((float)random.NextDouble() * viewport.X, ArenaPadding),
            _ => new Vector2((float)random.NextDouble() * viewport.X, viewport.Y - ArenaPadding)
        };
        enemies.Add(new Enemy(position, 70f + level * 8f));
    }

    private void UpdateEnemies(float delta)
    {
        // Iterate backwards because defeated or colliding enemies are removed from the list here.
        for (int index = enemies.Count - 1; index >= 0; index--)
        {
            Enemy enemy = enemies[index];
            enemy.Speed = 72f + elapsed * 0.15f + kills / 5 * EnemySpeedPerKillTier + (level - 1) * 5f;
            // DirectionTo gives the shortest straight-line chase toward the player.
            Vector2 desiredPosition = enemy.Position + enemy.Position.DirectionTo(playerPosition) * enemy.Speed * delta;
            if (!CollidesWithMaze(desiredPosition, enemy.Radius))
                enemy.Position = desiredPosition;
            else
            {
                Vector2 horizontalPosition = new(desiredPosition.X, enemy.Position.Y);
                Vector2 verticalPosition = new(enemy.Position.X, desiredPosition.Y);
                if (!CollidesWithMaze(horizontalPosition, enemy.Radius))
                    enemy.Position.X = horizontalPosition.X;
                if (!CollidesWithMaze(verticalPosition, enemy.Radius))
                    enemy.Position.Y = verticalPosition.Y;
            }
            if (enemy.Position.DistanceTo(playerPosition) <= PlayerRadius + enemy.Radius)
            {
                health -= 18f;
                enemies.RemoveAt(index);
                if (health <= 0f)
                    gameOver = true;
            }
        }
    }

    private void TryFire(float delta)
    {
        // Fire automatically when the cooldown expires. The nearest enemy wins over the mouse target.
        fireTimer -= delta;
        if (fireTimer > 0f)
            return;

        fireTimer = FireInterval;
        Vector2 target = GetGlobalMousePosition();
        float nearestDistance = float.MaxValue;
        foreach (Enemy enemy in enemies)
        {
            float distance = playerPosition.DistanceTo(enemy.Position);
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                target = enemy.Position;
            }
        }

        Vector2 direction = playerPosition.DirectionTo(target);
        if (direction != Vector2.Zero)
            projectiles.Add(new Projectile(playerPosition, direction));
    }

    private void UpdateProjectiles(float delta)
    {
        // Projectiles are also updated backwards because collisions can remove them during this loop.
        for (int projectileIndex = projectiles.Count - 1; projectileIndex >= 0; projectileIndex--)
        {
            Projectile projectile = projectiles[projectileIndex];
            projectile.Position += projectile.Direction * projectile.Speed * delta;
            bool removeProjectile = projectile.Position.DistanceTo(playerPosition) > 1200f || CollidesWithMaze(projectile.Position, projectile.Radius);

            for (int enemyIndex = enemies.Count - 1; enemyIndex >= 0 && !removeProjectile; enemyIndex--)
            {
                Enemy enemy = enemies[enemyIndex];
                if (projectile.Position.DistanceTo(enemy.Position) <= enemy.Radius + projectile.Radius)
                {
                    enemy.Health -= 35f;
                    removeProjectile = true;
                    if (enemy.Health <= 0f)
                    {
                        // A kill changes both progression and the speed tier used by enemies.
                        enemies.RemoveAt(enemyIndex);
                        kills++;
                        level = kills / KillsPerLevel + 1;
                    }
                }
            }

            if (removeProjectile)
                projectiles.RemoveAt(projectileIndex);
        }
    }

    private void Restart()
    {
        // Reset all mutable state so a retry starts like a brand-new run.
        enemies.Clear();
        projectiles.Clear();
        playerPosition = FindSafeStartPosition(GetViewportRect().Size);
        health = 100f;
        elapsed = 0f;
        kills = 0;
        level = 1;
        spawnTimer = 0f;
        gameOver = false;
    }

    public override void _Draw()
    {
        // _Draw is presentation only: it visualizes the state calculated by _Process.
        Vector2 viewport = GetViewportRect().Size;
        DrawRect(new Rect2(Vector2.Zero, viewport), new Color("101820"));
        DrawRect(new Rect2(ArenaPadding, ArenaPadding, viewport.X - ArenaPadding * 2f, viewport.Y - ArenaPadding * 2f), new Color("162936"), false, 3f);

        foreach (Rect2 wall in mazeWalls)
        {
            DrawRect(wall, new Color("34515a"));
            DrawRect(wall.Grow(-4f), new Color("203b43"));
        }

        foreach (Enemy enemy in enemies)
        {
            DrawCircle(enemy.Position, enemy.Radius, new Color("e85d5d"));
            DrawCircle(enemy.Position, enemy.Radius - 5f, new Color("9f354d"));
        }
        foreach (Projectile projectile in projectiles)
            DrawCircle(projectile.Position, projectile.Radius, new Color("f5c451"));

        DrawPlayer();
        DrawHud(viewport);

        if (gameOver)
        {
            DrawRect(new Rect2(Vector2.Zero, viewport), new Color(0f, 0f, 0f, 0.68f));
            DrawString(ThemeDB.FallbackFont, viewport / 2f + new Vector2(-115f, -15f), "GAME OVER", HorizontalAlignment.Left, -1, 32, Colors.White);
            DrawString(ThemeDB.FallbackFont, viewport / 2f + new Vector2(-155f, 30f), "Press R to restart", HorizontalAlignment.Left, -1, 20, new Color("b8c9c7"));
        }
    }

    private void DrawHud(Vector2 viewport)
    {
        DrawString(ThemeDB.FallbackFont, new Vector2(54f, 30f), "ARENA SURVIVOR", HorizontalAlignment.Left, -1, 18, new Color("d9f0e8"));
        DrawString(ThemeDB.FallbackFont, new Vector2(viewport.X - 160f, 30f), $"KILLS  {kills:00}", HorizontalAlignment.Left, -1, 18, new Color("f5c451"));
        DrawString(ThemeDB.FallbackFont, new Vector2(viewport.X / 2f - 32f, 30f), FormatTime(elapsed), HorizontalAlignment.Left, -1, 18, Colors.White);
        DrawString(ThemeDB.FallbackFont, new Vector2(viewport.X / 2f - 32f, 54f), $"LEVEL {level}", HorizontalAlignment.Left, -1, 15, new Color("61c0bf"));
        DrawRect(new Rect2(54f, viewport.Y - 34f, 220f, 12f), new Color("293d45"));
        DrawRect(new Rect2(54f, viewport.Y - 34f, 220f * Mathf.Max(0f, health / 100f), 12f), new Color("61c0bf"));
        DrawString(ThemeDB.FallbackFont, new Vector2(284f, viewport.Y - 23f), $"HP {Mathf.Max(0f, health):000}", HorizontalAlignment.Left, -1, 16, Colors.White);
        DrawString(ThemeDB.FallbackFont, new Vector2(54f, viewport.Y - 58f), "WASD / ARROWS  MOVE     AUTO-FIRE  ACTIVE", HorizontalAlignment.Left, -1, 14, new Color("89a5a3"));
    }

    private void BuildMaze()
    {
        // Rect2 values are wall rectangles: x/y is the top-left corner, followed by width/height.
        mazeWalls.Add(new Rect2(250f, 100f, 34f, 190f));
        mazeWalls.Add(new Rect2(250f, 430f, 34f, 190f));
        mazeWalls.Add(new Rect2(490f, 80f, 34f, 190f));
        mazeWalls.Add(new Rect2(490f, 450f, 34f, 190f));
        mazeWalls.Add(new Rect2(730f, 100f, 34f, 190f));
        mazeWalls.Add(new Rect2(730f, 430f, 34f, 190f));
        mazeWalls.Add(new Rect2(970f, 80f, 34f, 190f));
        mazeWalls.Add(new Rect2(970f, 450f, 34f, 190f));
        mazeWalls.Add(new Rect2(300f, 330f, 150f, 34f));
        mazeWalls.Add(new Rect2(590f, 330f, 150f, 34f));
        mazeWalls.Add(new Rect2(880f, 330f, 150f, 34f));
    }

    private Vector2 FindSafeStartPosition(Vector2 viewport)
    {
        // Try several known positions so changes to the maze do not trap the player at startup.
        Vector2 center = viewport / 2f;
        Vector2[] candidates =
        {
            center + new Vector2(0f, -100f),
            center + new Vector2(0f, 100f),
            center + new Vector2(-100f, 0f),
            center + new Vector2(100f, 0f),
            center
        };

        foreach (Vector2 candidate in candidates)
        {
            if (!CollidesWithMaze(candidate, PlayerRadius))
                return candidate;
        }
        return new Vector2(ArenaPadding + PlayerRadius, ArenaPadding + PlayerRadius);
    }

    private void DrawPlayer()
    {
        // Several simple 2D shapes layered with offsets create a readable top-down 3D-style character.
        Vector2 shadowPosition = playerPosition + new Vector2(0f, 11f);
        DrawEllipse(shadowPosition, new Vector2(23f, 9f), new Color(0f, 0f, 0f, 0.35f));
        DrawEllipse(playerPosition + new Vector2(0f, 5f), new Vector2(18f, 13f), new Color("2e777c"));
        DrawCircle(playerPosition + new Vector2(0f, -4f), 17f, new Color("61c0bf"));
        DrawCircle(playerPosition + new Vector2(-5f, -10f), 7f, new Color("d9f0e8"));
        DrawCircle(playerPosition + new Vector2(5f, -7f), 3f, new Color("f5c451"));
    }

    private void DrawEllipse(Vector2 center, Vector2 radius, Color color)
    {
        const int segments = 24;
        Vector2[] points = new Vector2[segments];
        for (int index = 0; index < segments; index++)
        {
            float angle = Mathf.Tau * index / segments;
            points[index] = center + new Vector2(Mathf.Cos(angle) * radius.X, Mathf.Sin(angle) * radius.Y);
        }
        DrawColoredPolygon(points, color);
    }

    private bool CollidesWithMaze(Vector2 position, float radius)
    {
        // Grow each wall by the moving object's radius, turning circle-vs-rectangle into a point test.
        foreach (Rect2 wall in mazeWalls)
        {
            if (wall.Grow(radius).HasPoint(position))
                return true;
        }
        return false;
    }

    private static string FormatTime(float seconds)
    {
        int totalSeconds = Mathf.FloorToInt(seconds);
        return $"{totalSeconds / 60:00}:{totalSeconds % 60:00}";
    }

    private sealed class Enemy
    {
        public Vector2 Position;
        public float Health = 70f;
        public readonly float Radius = 15f;
        public float Speed;

        public Enemy(Vector2 position, float speed)
        {
            Position = position;
            Speed = speed;
        }
    }

    private sealed class Projectile
    {
        public Vector2 Position;
        public readonly Vector2 Direction;
        public readonly float Radius = 5f;
        public readonly float Speed = 620f;

        public Projectile(Vector2 position, Vector2 direction)
        {
            Position = position;
            Direction = direction;
        }
    }
}