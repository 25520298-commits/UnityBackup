-- Tự động tạo database gameauthdb cho ASP.NET Core GameBackend nếu chưa tồn tại
SELECT 'CREATE DATABASE gameauthdb'
WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'gameauthdb')\gexec
