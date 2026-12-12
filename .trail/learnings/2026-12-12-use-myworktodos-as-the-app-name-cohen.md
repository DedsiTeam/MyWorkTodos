---
title: Use MyWorkTodos as the app name in every locale
author: Cohen
date: 2026-12-12
branch: main
id: l-e7d75620
scope: repo
status: active
src: agent
touches:
  - Assets/app-icon.png
  - Assets/app.ico
  - MainWindow.xaml
  - McpServer.cs
  - README.md
  - TrayIcon.cs
  - installer/setup.iss
  - pack.bat
---

## Decided
Use MyWorkTodos in the window, tray and installer because the user explicitly wants the same English app name even in Chinese.
## Tried and ruled out
The user rejected the previous localized display name.
## Watch out
Keep other UI text localized.
