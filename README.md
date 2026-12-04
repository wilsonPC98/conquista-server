# Conquista 2.0 (Parche 5517) — Servidor Privado Local

Emulador de servidor privado para **Conquista Online (parche 5517)** basado en **FoxConquer5517 / World Conquer Source V2**, adaptado y compilado para **.NET 8** + **MariaDB 10.11**.

## Ramas de Git
- `main`: rama base protegida (no se modifica sin aprobación).
- `dev`: rama de desarrollo y pruebas donde se aplican mejoras, correcciones y configuraciones.

## Requisitos instalados en este equipo
- **.NET 8 SDK** (`%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe`)
- **MariaDB 10.11 portátil** (`C:\Users\elmae\tools\mariadb`) con bases de datos `accountzf` y `zf` ya importadas.
- **ConquerLoader v1.0.1.0** (`..\conquer-loader\release\ConquerLoader.exe`) listo para enlazar al cliente 5517.

## Perfil equilibrado configurable (`Config/MsgServer/Shell.ini`)
Bajo la sección `[Rates]` puedes ajustar sin recompilar:
- `EXP_RATE=5` (experiencia x5)
- `DROP_RATE=2` (probabilidad de drop de Meteors / DragonBalls x2)
- `MONEY_RATE=3` (oro de monstruos x3)
- `CP_RATE=1` (CPs de monstruos x1)
- `START_MONEY=100000`, `START_EMONEY=25`, `START_BOUND_EMONEY=4300`

## Panel Local de Administración y Registro Whirlpool (`Tools/AdminPanel`)
Permite crear cuentas con hash **Whirlpool**, asignar rol (`Normal`, `GM`, `PM`), ajustar nivel/oro/CPs/VIP y monitorear puertos en `http://127.0.0.1:5050`:
```powershell
.\scripts\start-admin.ps1
```

## Cómo compilar, arrancar y enlazar el cliente
1. Compilar:
   ```powershell
   & "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" build FoxConquer5517.sln
   ```
2. Iniciar servidores en local (`MariaDB`, `LoginServer` en `9958`, `MsgServer` en `5816`):
   ```powershell
   .\scripts\start-servers.ps1
   ```
3. Cuando descargues el cliente limpio de **Conquista Online parche 5517**, enlaza el loader automáticamente:
   ```powershell
   .\scripts\setup-client-loader.ps1 -ClientPath "C:\Ruta\De\Tu\Cliente5517"
   ```
   Luego abre `ConquerLoader.exe` dentro de esa carpeta y elige el servidor `Conquista`.
