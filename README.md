# Conquista 2.0 (Parche 5517) — Servidor Privado Local

Emulador de servidor privado para **Conquista Online (parche 5517)** basado en **FoxConquer5517 / World Conquer Source V2**, adaptado y compilado para **.NET 8** + **MariaDB 10.11**.

## Ramas de Git
- `main`: rama base protegida (no se modifica sin aprobación).
- `dev`: rama de desarrollo y pruebas donde se aplican mejoras, correcciones y configuraciones.

## Requisitos instalados en este equipo
- **.NET 8 SDK** (`%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe`)
- **MariaDB 10.11 portátil** (`C:\Users\elmae\tools\mariadb`) con bases de datos `accountzf` y `zf` ya importadas.

## Estructura añadida para desarrollo local
- `Config/LoginServer/Login.cfg` y `Config/MsgServer/{Login.cfg, Shell.ini}`: configuración lista para `127.0.0.1` (puerto MariaDB `3306`, usuario `root`, contraseña `conquista123`).
- `scripts/init-db.ps1`: inicializa MariaDB e importa `Database/accountzf.sql`, `Database/zf.sql`, `Database/fix_cq_levexp.sql` y `Database/cq_action_mod.sql`.
- `scripts/prepare-runtime.ps1`: copia los `.cfg`, `.ini`, `GameMap.dat`, `ini/` y `Maps/` a las carpetas compiladas (`bin/Debug/net8.0`).
- `scripts/start-servers.ps1`: inicia MariaDB (si no está activa), `LoginServer.exe` y `MsgServer.exe`.
- `scripts/test-smoke.ps1`: prueba automatizada de arranque y verificación de puertos (`9958`, `9865`, `5816`).

## Cómo compilar y arrancar
1. Compilar:
   ```powershell
   & "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" build FoxConquer5517.sln
   ```
2. Iniciar servidores en local:
   ```powershell
   .\scripts\start-servers.ps1
   ```
3. Puertos activos:
   - `LoginServer`: `9958` (clientes) y `9865` (enlace interno con `MsgServer`)
   - `MsgServer`: `5816` (mundo del juego)
   - `MariaDB`: `3306`

## Cliente necesario para probar
Para entrar al juego necesitarás un cliente de **Conquista Online parche 5517** junto con un loader (por ejemplo `ConquerLoader`) apuntando a `127.0.0.1:9958` y servidor llamado `Conquista`.
