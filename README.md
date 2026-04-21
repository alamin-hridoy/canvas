# Canvas Room

Canvas Room is a collaborative drawing board built with ASP.NET Core 8, vanilla JavaScript, and native WebSockets.

## Features

- No-auth entrance with nickname persistence.
- Board gallery with live summaries and canvas previews.
- Shared drawing board with realtime updates over WebSockets.
- Persistent storage in PostgreSQL when `DATABASE_URL` or `BOARD_DATABASE_URL` is configured.
- Local JSON fallback in `App_Data/boards.json` when no database connection string is configured.
- Multiple pages per board with sidebar previews plus add/remove controls.
- Drawing tools: pen, rectangle, ellipse, text, and eraser.
- Nickname-based permissions for viewing, editing, page management, and permission management.
- Zoomable fullscreen workspace and JPEG export.

## Storage configuration

For production, set one of these environment variables:

- `DATABASE_URL`
- `BOARD_DATABASE_URL`

The app will create its `boards` table automatically and use PostgreSQL for persistence. If neither variable is set, it falls back to local file storage.

## Run locally

```bash
dotnet run
```

The app starts on `http://localhost:10000` by default, or on the port provided through the `PORT` environment variable.

## Run with Docker

Build the image:

```bash
docker build -t canvas-room .
```

Run the container:

```bash
docker run -p 10000:10000 -e PORT=10000 canvas-room
```

The app will be available at `http://localhost:10000`.
