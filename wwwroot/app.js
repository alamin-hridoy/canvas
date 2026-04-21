const state = {
  nickname: localStorage.getItem("canvas-room:nickname") || "",
  boards: [],
  activeBoard: null,
  activePageId: null,
  tool: "pen",
  color: "#0f172a",
  strokeWidth: 5,
  zoom: 1,
  socket: null,
  drawing: null
};

const boardGrid = document.querySelector("#boardGrid");
const heroView = document.querySelector("#heroView");
const workspaceView = document.querySelector("#workspaceView");
const workspaceSidebar = document.querySelector("#workspaceSidebar");
const boardListView = document.querySelector("#boardListView");
const boardTitle = document.querySelector("#boardTitle");
const workspaceBoardName = document.querySelector("#workspaceBoardName");
const workspaceNotice = document.querySelector("#workspaceNotice");
const nicknameInput = document.querySelector("#nicknameInput");
const colorPicker = document.querySelector("#colorPicker");
const strokeRange = document.querySelector("#strokeRange");
const strokeValue = document.querySelector("#strokeValue");
const zoomValue = document.querySelector("#zoomValue");
const pageList = document.querySelector("#pageList");
const presencePill = document.querySelector("#presencePill");
const accessSummary = document.querySelector("#accessSummary");
const restrictionToggle = document.querySelector("#restrictionToggle");
const permissionForm = document.querySelector("#permissionForm");
const permissionNicknameInput = document.querySelector("#permissionNicknameInput");
const permissionRoleSelect = document.querySelector("#permissionRoleSelect");
const permissionList = document.querySelector("#permissionList");
const createBoardDialog = document.querySelector("#createBoardDialog");
const boardNameInput = document.querySelector("#boardNameInput");
const viewport = document.querySelector("#canvasViewport");
const surface = document.querySelector("#canvasSurface");
const boardCanvas = document.querySelector("#boardCanvas");
const overlayCanvas = document.querySelector("#overlayCanvas");
const boardCtx = boardCanvas.getContext("2d");
const overlayCtx = overlayCanvas.getContext("2d");
const BOARD_BACKGROUND = "#fffdf8";

nicknameInput.value = state.nickname;
colorPicker.value = state.color;
strokeRange.value = String(state.strokeWidth);
strokeValue.textContent = `${state.strokeWidth} px`;

document.querySelector("#saveNicknameButton").addEventListener("click", async () => {
  saveNickname();
  if (state.activeBoard) {
    await openBoard(state.activeBoard.id);
  }
});
document.querySelector("#openCreateBoardButton").addEventListener("click", () => {
  boardNameInput.value = "";
  createBoardDialog.showModal();
  setTimeout(() => boardNameInput.focus(), 30);
});
document.querySelector("#createBoardForm").addEventListener("submit", async (event) => {
  event.preventDefault();
  await createBoard();
});
document.querySelector("#leaveBoardButton").addEventListener("click", leaveBoard);
document.querySelector("#addPageButton").addEventListener("click", addPage);
document.querySelector("#deletePageButton").addEventListener("click", deleteActivePage);
document.querySelector("#exportButton").addEventListener("click", exportCurrentPage);
document.querySelector("#zoomInButton").addEventListener("click", () => setZoom(state.zoom + 0.1));
document.querySelector("#zoomOutButton").addEventListener("click", () => setZoom(state.zoom - 0.1));
restrictionToggle.addEventListener("change", updateRestrictionMode);
permissionForm.addEventListener("submit", savePermissionEntry);
permissionList.addEventListener("click", handlePermissionListClick);

document.querySelector("#toolButtons").addEventListener("click", (event) => {
  const button = event.target.closest("[data-tool]");
  if (!button || button.disabled) {
    return;
  }

  state.tool = button.dataset.tool;
  document.querySelectorAll(".tool-button").forEach((item) => item.classList.toggle("is-active", item === button));
});

colorPicker.addEventListener("input", () => {
  state.color = colorPicker.value;
});

strokeRange.addEventListener("input", () => {
  state.strokeWidth = Number(strokeRange.value);
  strokeValue.textContent = `${state.strokeWidth} px`;
});

overlayCanvas.addEventListener("pointerdown", handlePointerDown);
overlayCanvas.addEventListener("pointermove", handlePointerMove);
window.addEventListener("pointerup", handlePointerUp);
window.addEventListener("pointercancel", handlePointerCancel);
overlayCanvas.addEventListener("click", handleTextPlacement);

viewport.addEventListener("wheel", (event) => {
  if (!event.ctrlKey) {
    return;
  }

  event.preventDefault();
  setZoom(state.zoom + (event.deltaY < 0 ? 0.08 : -0.08));
}, { passive: false });

void bootstrap();

async function bootstrap() {
  await refreshBoards();
  setZoom(1);
}

async function refreshBoards() {
  const response = await fetch("/api/boards");
  state.boards = await response.json();
  renderBoardList();
}

function renderBoardList() {
  if (state.boards.length === 0) {
    boardGrid.innerHTML = `<div class="board-card"><h3>No boards yet</h3><p>Create the first one and invite the team in.</p></div>`;
    return;
  }

  boardGrid.innerHTML = "";
  for (const board of state.boards) {
    const card = document.createElement("article");
    card.className = "board-card";
    card.innerHTML = `
      <canvas class="board-preview" width="400" height="258"></canvas>
      <div class="board-card-head">
        <h3>${escapeHtml(board.name)}</h3>
        ${board.isPermissionControlled ? '<span class="board-chip">Restricted</span>' : ""}
      </div>
      <div class="board-meta"><span>${board.pageCount} page${board.pageCount === 1 ? "" : "s"}</span><span>${board.elementCount} items</span></div>
      <div class="board-meta"><span>${escapeHtml(board.createdBy)}</span><span>${formatDate(board.updatedAtUtc)}</span></div>
    `;
    card.addEventListener("click", () => openBoard(board.id));
    boardGrid.append(card);
    const previewCanvas = card.querySelector("canvas");
    renderElementsToCanvas(previewCanvas.getContext("2d"), board.previewElements || [], previewCanvas.width, previewCanvas.height, 0.12, {
      backgroundColor: BOARD_BACKGROUND
    });
  }
}

async function createBoard() {
  saveNickname();
  const name = boardNameInput.value.trim();
  if (!name) {
    boardNameInput.focus();
    return;
  }

  const response = await fetch("/api/boards", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({
      name,
      nickname: state.nickname
    })
  });

  if (!response.ok) {
    alert(await readErrorMessage(response, "Could not create the board."));
    return;
  }

  createBoardDialog.close();
  const board = await response.json();
  await refreshBoards();
  await openBoard(board.id);
}

async function openBoard(boardId) {
  saveNickname();
  const response = await fetch(`/api/boards/${boardId}?nickname=${encodeURIComponent(state.nickname)}`);
  if (response.status === 403) {
    if (state.activeBoard?.id === boardId) {
      leaveBoard();
    }
    alert("You do not have access to this board.");
    return;
  }

  if (!response.ok) {
    alert(await readErrorMessage(response, "This board could not be loaded."));
    return;
  }

  const board = await response.json();
  state.activeBoard = board;
  if (!board.pages.some((page) => page.id === state.activePageId)) {
    state.activePageId = board.pages[0]?.id || null;
  }

  heroView.classList.add("is-hidden");
  workspaceView.classList.remove("is-hidden");
  workspaceSidebar.classList.remove("is-hidden");
  boardListView.classList.add("is-hidden");
  boardTitle.textContent = board.name;
  workspaceBoardName.textContent = board.name;
  renderWorkspace();
  connectSocket(boardId);
}

function leaveBoard() {
  if (state.socket) {
    state.socket.close();
    state.socket = null;
  }

  state.activeBoard = null;
  state.activePageId = null;
  heroView.classList.remove("is-hidden");
  workspaceView.classList.add("is-hidden");
  workspaceSidebar.classList.add("is-hidden");
  boardListView.classList.remove("is-hidden");
  presencePill.textContent = "Disconnected";
  workspaceNotice.textContent = "";
  workspaceNotice.classList.add("is-hidden");
  clearCanvas(overlayCtx, overlayCanvas);
}

function connectSocket(boardId) {
  if (state.socket) {
    state.socket.close();
  }

  const protocol = location.protocol === "https:" ? "wss" : "ws";
  const nickname = encodeURIComponent(state.nickname);
  const socket = new WebSocket(`${protocol}://${location.host}/ws/boards/${boardId}?nickname=${nickname}`);
  let settled = false;
  let reconnectScheduled = false;
  const connectTimeout = window.setTimeout(() => {
    if (state.socket === socket && socket.readyState === WebSocket.CONNECTING) {
      presencePill.textContent = "Connection delayed";
      socket.close();
    }
  }, 4000);

  state.socket = socket;
  presencePill.textContent = "Connecting...";

  socket.addEventListener("open", () => {
    if (state.socket === socket) {
      settled = true;
      window.clearTimeout(connectTimeout);
      presencePill.textContent = `Live as ${state.nickname}`;
    }
  });

  socket.addEventListener("error", () => {
    if (state.socket === socket) {
      presencePill.textContent = "Connection failed";
    }
  });

  socket.addEventListener("close", () => {
    if (state.socket === socket && state.activeBoard?.id === boardId) {
      window.clearTimeout(connectTimeout);
      presencePill.textContent = "Reconnecting...";
      if (!reconnectScheduled) {
        reconnectScheduled = true;
        setTimeout(() => {
          if (state.socket === socket && state.activeBoard?.id === boardId) {
            connectSocket(boardId);
          }
        }, settled ? 1500 : 800);
      }
    }
  });

  socket.addEventListener("message", (event) => {
    if (state.socket === socket) {
      const message = JSON.parse(event.data);
      applySocketMessage(message);
    }
  });
}

function applySocketMessage(message) {
  if (!state.activeBoard || state.activeBoard.id !== message.boardId) {
    return;
  }

  if (message.type === "boardReloaded" && message.board) {
    applyBoardSnapshot(message.board, true);
    return;
  }

  if (message.type === "elementAdded") {
    const page = state.activeBoard.pages.find((item) => item.id === message.pageId);
    if (page) {
      page.elements.push(message.element);
    }
  }

  if (message.type === "elementRemoved") {
    const page = state.activeBoard.pages.find((item) => item.id === message.pageId);
    if (page) {
      page.elements = page.elements.filter((item) => item.id !== message.elementId);
    }
  }

  if (message.type === "pageAdded" && message.page) {
    state.activeBoard.pages.push(message.page);
    state.activePageId = message.page.id;
  }

  if (message.type === "pageDeleted") {
    state.activeBoard.pages = state.activeBoard.pages.filter((page) => page.id !== message.pageId);
    if (state.activePageId === message.pageId) {
      state.activePageId = state.activeBoard.pages[0]?.id || null;
    }
  }

  renderWorkspace();
  void refreshBoards();
}

function applyBoardSnapshot(board, fromSocket = false) {
  state.activeBoard = board;
  if (!board.pages.some((page) => page.id === state.activePageId)) {
    state.activePageId = board.pages[0]?.id || null;
  }

  const access = getBoardAccess(board, state.nickname);
  if (!access.canView) {
    if (fromSocket) {
      alert("Your access to this board changed.");
    }
    leaveBoard();
    void refreshBoards();
    return;
  }

  boardTitle.textContent = board.name;
  workspaceBoardName.textContent = board.name;
  renderWorkspace();
  void refreshBoards();
}

function renderWorkspace() {
  renderPages();
  renderPermissions();
  renderActiveBoard();
  applyWorkspaceAccess();
}

function renderPages() {
  const pages = state.activeBoard?.pages || [];
  pageList.innerHTML = "";

  for (const page of pages) {
    const element = document.createElement("button");
    element.type = "button";
    element.className = `page-item${page.id === state.activePageId ? " is-active" : ""}`;
    element.innerHTML = `
      <canvas class="page-item-preview" width="160" height="104"></canvas>
      <span class="page-item-name">${escapeHtml(page.name)}</span>
      <small>${page.elements.length} item${page.elements.length === 1 ? "" : "s"}</small>
    `;
    element.addEventListener("click", () => {
      state.activePageId = page.id;
      renderPages();
      renderActiveBoard();
      applyWorkspaceAccess();
    });
    pageList.append(element);

    const previewCanvas = element.querySelector("canvas");
    renderElementsToCanvas(previewCanvas.getContext("2d"), page.elements, previewCanvas.width, previewCanvas.height, 0.05, {
      backgroundColor: BOARD_BACKGROUND
    });
  }
}

function renderPermissions() {
  const board = state.activeBoard;
  if (!board) {
    return;
  }

  const access = getBoardAccess(board, state.nickname);
  const statusLabel = board.isPermissionControlled ? "Restricted board" : "Open collaboration";
  const roleLabel = getRoleLabel(access);
  accessSummary.textContent = `${statusLabel} • You are ${roleLabel}`;

  restrictionToggle.checked = board.isPermissionControlled;
  restrictionToggle.disabled = !access.canManagePermissions;
  permissionNicknameInput.disabled = !access.canManagePermissions;
  permissionRoleSelect.disabled = !access.canManagePermissions;
  permissionForm.querySelector("button").disabled = !access.canManagePermissions;

  permissionList.innerHTML = "";
  const ownerItem = document.createElement("div");
  ownerItem.className = "permission-item";
  ownerItem.innerHTML = `
    <div>
      <strong>${escapeHtml(board.createdBy)}</strong>
      <span>Owner</span>
    </div>
    <span class="permission-role-chip">Full access</span>
  `;
  permissionList.append(ownerItem);

  if (board.permissions.length === 0) {
    const emptyItem = document.createElement("div");
    emptyItem.className = "permission-empty";
    emptyItem.textContent = board.isPermissionControlled
      ? "Only the owner and listed teammates can access this board."
      : "Everyone can view and edit until restricted mode is enabled.";
    permissionList.append(emptyItem);
    return;
  }

  for (const entry of [...board.permissions].sort((left, right) => left.nickname.localeCompare(right.nickname))) {
    const item = document.createElement("div");
    item.className = "permission-item";
    item.innerHTML = `
      <div>
        <strong>${escapeHtml(entry.nickname)}</strong>
        <span>${describePermission(entry)}</span>
      </div>
      <div class="permission-actions">
        <span class="permission-role-chip">${getRoleLabel(entry)}</span>
        ${access.canManagePermissions ? `<button type="button" class="ghost-button compact-button" data-remove-nickname="${escapeHtml(entry.nickname)}">Remove</button>` : ""}
      </div>
    `;
    permissionList.append(item);
  }
}

function applyWorkspaceAccess() {
  const access = getActiveAccess();
  const canView = access?.canView;
  const canEdit = access?.canEdit;
  const canManagePages = access?.canManagePages;

  overlayCanvas.style.pointerEvents = canEdit ? "auto" : "none";
  document.querySelectorAll(".tool-button").forEach((button) => {
    button.disabled = !canEdit;
  });
  colorPicker.disabled = !canEdit;
  strokeRange.disabled = !canEdit;
  document.querySelector("#addPageButton").disabled = !canManagePages;
  document.querySelector("#deletePageButton").disabled = !canManagePages || (state.activeBoard?.pages.length || 0) <= 1;
  document.querySelector("#exportButton").disabled = !canView;

  if (!canView) {
    workspaceNotice.textContent = "This board is hidden from your current nickname.";
    workspaceNotice.classList.remove("is-hidden");
    return;
  }

  if (!canEdit) {
    workspaceNotice.textContent = "You can view this board, but drawing tools are disabled for your nickname.";
    workspaceNotice.classList.remove("is-hidden");
    return;
  }

  if (canEdit && !canManagePages) {
    workspaceNotice.textContent = "You can draw here, but page management stays with higher-permission teammates.";
    workspaceNotice.classList.remove("is-hidden");
    return;
  }

  workspaceNotice.textContent = "";
  workspaceNotice.classList.add("is-hidden");
}

function renderActiveBoard() {
  clearCanvas(boardCtx, boardCanvas);
  clearCanvas(overlayCtx, overlayCanvas);
  const page = getActivePage();
  if (!page) {
    return;
  }

  renderElementsToCanvas(boardCtx, page.elements, boardCanvas.width, boardCanvas.height, 1, {
    backgroundColor: BOARD_BACKGROUND
  });
}

function handlePointerDown(event) {
  const access = getActiveAccess();
  if (!state.activeBoard || !state.activePageId || !access?.canEdit) {
    return;
  }

  const point = getCanvasPoint(event);
  if (state.tool === "eraser") {
    eraseAtPoint(point);
    return;
  }

  if (state.tool === "text") {
    return;
  }

  state.drawing = {
    pointerId: event.pointerId,
    start: point,
    current: point,
    points: [point]
  };
  overlayCanvas.setPointerCapture(event.pointerId);
}

function handlePointerMove(event) {
  if (!state.drawing) {
    return;
  }

  const point = getCanvasPoint(event);
  state.drawing.current = point;
  state.drawing.points.push(point);
  clearCanvas(overlayCtx, overlayCanvas);
  const draftElement = buildDraftElement();
  if (draftElement) {
    drawElement(overlayCtx, draftElement);
  }
}

function handlePointerUp(event) {
  if (!state.drawing || event.pointerId !== state.drawing.pointerId) {
    return;
  }

  const element = buildDraftElement();
  try {
    if (overlayCanvas.hasPointerCapture(event.pointerId)) {
      overlayCanvas.releasePointerCapture(event.pointerId);
    }
  } catch {
  }
  state.drawing = null;
  clearCanvas(overlayCtx, overlayCanvas);
  if (element) {
    sendSocket({
      action: "addElement",
      actor: state.nickname,
      pageId: state.activePageId,
      element
    });
  }
}

function handlePointerCancel(event) {
  if (!state.drawing || event.pointerId !== state.drawing.pointerId) {
    return;
  }

  try {
    if (overlayCanvas.hasPointerCapture(event.pointerId)) {
      overlayCanvas.releasePointerCapture(event.pointerId);
    }
  } catch {
  }

  state.drawing = null;
  clearCanvas(overlayCtx, overlayCanvas);
}

function buildDraftElement() {
  if (!state.drawing) {
    return null;
  }

  const { start, current, points } = state.drawing;
  if (state.tool === "pen") {
    if ((points || []).length < 2 || getStrokeLength(points) < 6) {
      return null;
    }

    return {
      type: "stroke",
      color: state.color,
      strokeWidth: state.strokeWidth,
      points
    };
  }

  const x = Math.min(start.x, current.x);
  const y = Math.min(start.y, current.y);
  const width = Math.abs(current.x - start.x);
  const height = Math.abs(current.y - start.y);

  if (width < 2 && height < 2) {
    return null;
  }

  return {
    type: state.tool,
    color: state.color,
    strokeWidth: state.strokeWidth,
    x,
    y,
    width,
    height
  };
}

function handleTextPlacement(event) {
  const access = getActiveAccess();
  if (state.tool !== "text" || !state.activePageId || !access?.canEdit) {
    return;
  }

  const text = prompt("Enter text");
  if (!text) {
    return;
  }

  const point = getCanvasPoint(event);
  sendSocket({
    action: "addElement",
    actor: state.nickname,
    pageId: state.activePageId,
    element: {
      type: "text",
      color: state.color,
      x: point.x,
      y: point.y,
      fontSize: Math.max(22, state.strokeWidth * 6),
      text
    }
  });
}

function eraseAtPoint(point) {
  const page = getActivePage();
  const access = getActiveAccess();
  if (!page || !access?.canEdit) {
    return;
  }

  const target = [...page.elements].reverse().find((element) => hitTest(element, point));
  if (!target) {
    return;
  }

  sendSocket({
    action: "removeElement",
    actor: state.nickname,
    pageId: state.activePageId,
    elementId: target.id
  });
}

function hitTest(element, point) {
  if (element.type === "stroke") {
    return (element.points || []).some((sample) => distance(sample, point) <= Math.max(10, element.strokeWidth + 4));
  }

  if (element.type === "text") {
    return point.x >= element.x && point.x <= element.x + (element.text?.length || 0) * (element.fontSize * 0.55) &&
      point.y <= element.y && point.y >= element.y - element.fontSize;
  }

  return point.x >= element.x && point.x <= element.x + element.width &&
    point.y >= element.y && point.y <= element.y + element.height;
}

function addPage() {
  const access = getActiveAccess();
  if (!state.activeBoard || !access?.canManagePages) {
    return;
  }

  sendSocket({
    action: "addPage",
    actor: state.nickname,
    pageName: `Page ${state.activeBoard.pages.length + 1}`
  });
}

function deleteActivePage() {
  const access = getActiveAccess();
  if (!state.activeBoard || !state.activePageId || state.activeBoard.pages.length <= 1 || !access?.canManagePages) {
    return;
  }

  sendSocket({
    action: "deletePage",
    actor: state.nickname,
    pageId: state.activePageId
  });
}

function exportCurrentPage() {
  const page = getActivePage();
  const access = getActiveAccess();
  if (!page || !access?.canView) {
    return;
  }

  const exportCanvas = document.createElement("canvas");
  exportCanvas.width = boardCanvas.width;
  exportCanvas.height = boardCanvas.height;
  const context = exportCanvas.getContext("2d");
  renderElementsToCanvas(context, page.elements, exportCanvas.width, exportCanvas.height, 1, {
    backgroundColor: BOARD_BACKGROUND
  });
  const link = document.createElement("a");
  link.href = exportCanvas.toDataURL("image/jpeg", 0.92);
  link.download = `${slugify(state.activeBoard.name)}-${slugify(page.name)}.jpg`;
  link.click();
}

async function updateRestrictionMode() {
  if (!state.activeBoard) {
    return;
  }

  const response = await fetch(`/api/boards/${state.activeBoard.id}/permissions/mode`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({
      actor: state.nickname,
      isRestricted: restrictionToggle.checked
    })
  });

  if (!response.ok) {
    alert(await readErrorMessage(response, "Could not update board access mode."));
    restrictionToggle.checked = !restrictionToggle.checked;
    return;
  }

  const board = await response.json();
  applyBoardSnapshot(board);
}

async function savePermissionEntry(event) {
  event.preventDefault();
  if (!state.activeBoard) {
    return;
  }

  const nickname = permissionNicknameInput.value.trim();
  if (!nickname) {
    permissionNicknameInput.focus();
    return;
  }

  const response = await fetch(`/api/boards/${state.activeBoard.id}/permissions`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({
      actor: state.nickname,
      nickname,
      role: permissionRoleSelect.value
    })
  });

  if (!response.ok) {
    alert(await readErrorMessage(response, "Could not save that permission entry."));
    return;
  }

  permissionNicknameInput.value = "";
  const board = await response.json();
  applyBoardSnapshot(board);
}

async function handlePermissionListClick(event) {
  const button = event.target.closest("[data-remove-nickname]");
  if (!button || !state.activeBoard) {
    return;
  }

  const nickname = button.dataset.removeNickname;
  const response = await fetch(`/api/boards/${state.activeBoard.id}/permissions/${encodeURIComponent(nickname)}?actor=${encodeURIComponent(state.nickname)}`, {
    method: "DELETE"
  });

  if (!response.ok) {
    alert(await readErrorMessage(response, "Could not remove that permission entry."));
    return;
  }

  const board = await response.json();
  applyBoardSnapshot(board);
}

function renderElementsToCanvas(context, elements, width, height, scale, options = {}) {
  clearCanvas(context, { width, height });
  if (options.backgroundColor) {
    context.save();
    context.fillStyle = options.backgroundColor;
    context.fillRect(0, 0, width, height);
    context.restore();
  }
  context.save();
  context.scale(scale, scale);
  for (const element of elements) {
    drawElement(context, element);
  }
  context.restore();
}

function drawElement(context, element) {
  context.save();
  context.strokeStyle = element.color || "#0f172a";
  context.fillStyle = element.color || "#0f172a";
  context.lineWidth = element.strokeWidth || 4;
  context.lineCap = "round";
  context.lineJoin = "round";

  if (element.type === "stroke") {
    const points = element.points || [];
    if (points.length < 1) {
      context.restore();
      return;
    }

    context.beginPath();
    context.moveTo(points[0].x, points[0].y);
    for (let index = 1; index < points.length; index += 1) {
      context.lineTo(points[index].x, points[index].y);
    }
    context.stroke();
  }

  if (element.type === "rect") {
    context.strokeRect(element.x, element.y, element.width, element.height);
  }

  if (element.type === "triangle") {
    context.beginPath();
    context.moveTo(element.x + (element.width / 2), element.y);
    context.lineTo(element.x + element.width, element.y + element.height);
    context.lineTo(element.x, element.y + element.height);
    context.closePath();
    context.stroke();
  }

  if (element.type === "diamond") {
    context.beginPath();
    context.moveTo(element.x + (element.width / 2), element.y);
    context.lineTo(element.x + element.width, element.y + (element.height / 2));
    context.lineTo(element.x + (element.width / 2), element.y + element.height);
    context.lineTo(element.x, element.y + (element.height / 2));
    context.closePath();
    context.stroke();
  }

  if (element.type === "star") {
    drawStar(context, element.x + (element.width / 2), element.y + (element.height / 2), element.width / 2, element.height / 2);
  }

  if (element.type === "ellipse") {
    context.beginPath();
    context.ellipse(
      element.x + element.width / 2,
      element.y + element.height / 2,
      Math.abs(element.width / 2),
      Math.abs(element.height / 2),
      0,
      0,
      Math.PI * 2
    );
    context.stroke();
  }

  if (element.type === "text") {
    context.font = `${element.fontSize || 28}px Georgia`;
    context.fillText(element.text || "", element.x, element.y);
  }

  context.restore();
}

function getCanvasPoint(event) {
  const rect = overlayCanvas.getBoundingClientRect();
  return {
    x: (event.clientX - rect.left) / state.zoom,
    y: (event.clientY - rect.top) / state.zoom
  };
}

function setZoom(nextZoom) {
  state.zoom = Math.max(0.4, Math.min(2.2, Number(nextZoom.toFixed(2))));
  surface.style.transform = `scale(${state.zoom})`;
  zoomValue.textContent = `${Math.round(state.zoom * 100)}%`;
}

function saveNickname() {
  state.nickname = (nicknameInput.value.trim() || "Anonymous");
  nicknameInput.value = state.nickname;
  localStorage.setItem("canvas-room:nickname", state.nickname);
  if (state.socket?.readyState === WebSocket.OPEN) {
    presencePill.textContent = `Live as ${state.nickname}`;
  }
}

function sendSocket(message) {
  if (!state.socket || state.socket.readyState !== WebSocket.OPEN) {
    alert("Realtime connection is not ready yet.");
    return;
  }

  state.socket.send(JSON.stringify(message));
}

function getActivePage() {
  return state.activeBoard?.pages.find((page) => page.id === state.activePageId) || null;
}

function getActiveAccess() {
  if (!state.activeBoard) {
    return null;
  }

  return getBoardAccess(state.activeBoard, state.nickname);
}

function getBoardAccess(board, nickname) {
  const normalizedNickname = normalizeNickname(nickname);
  const ownerNickname = normalizeNickname(board.createdBy);
  if (normalizedNickname && normalizedNickname === ownerNickname) {
    return {
      nickname: normalizedNickname,
      canView: true,
      canEdit: true,
      canManagePages: true,
      canManagePermissions: true,
      isOwner: true
    };
  }

  const entry = (board.permissions || []).find((item) => normalizeNickname(item.nickname) === normalizedNickname);
  if (entry) {
    return {
      nickname: normalizedNickname,
      canView: !!entry.canView,
      canEdit: !!entry.canEdit,
      canManagePages: !!entry.canManagePages,
      canManagePermissions: !!entry.canManagePermissions,
      isOwner: false
    };
  }

  if (!board.isPermissionControlled) {
    return {
      nickname: normalizedNickname,
      canView: true,
      canEdit: true,
      canManagePages: false,
      canManagePermissions: false,
      isOwner: false
    };
  }

  return {
    nickname: normalizedNickname,
    canView: false,
    canEdit: false,
    canManagePages: false,
    canManagePermissions: false,
    isOwner: false
  };
}

function getRoleLabel(accessOrEntry) {
  if (accessOrEntry.isOwner) {
    return "owner";
  }

  if (accessOrEntry.canManagePermissions) {
    return "admin";
  }

  if (accessOrEntry.canManagePages) {
    return "page manager";
  }

  if (accessOrEntry.canEdit) {
    return "editor";
  }

  if (accessOrEntry.canView) {
    return "viewer";
  }

  return "blocked";
}

function describePermission(entry) {
  if (entry.canManagePermissions) {
    return "Can view, draw, manage pages, and assign permissions";
  }

  if (entry.canManagePages) {
    return "Can view, draw, and manage pages";
  }

  if (entry.canEdit) {
    return "Can view and draw";
  }

  if (entry.canView) {
    return "Can open the board in view mode";
  }

  return "No board access";
}

async function readErrorMessage(response, fallback) {
  try {
    const payload = await response.json();
    return payload.error || fallback;
  } catch {
    return fallback;
  }
}

function clearCanvas(context, canvas) {
  context.clearRect(0, 0, canvas.width, canvas.height);
}

function distance(a, b) {
  return Math.hypot(a.x - b.x, a.y - b.y);
}

function getStrokeLength(points) {
  let length = 0;
  for (let index = 1; index < points.length; index += 1) {
    length += distance(points[index - 1], points[index]);
  }
  return length;
}

function drawStar(context, centerX, centerY, radiusX, radiusY) {
  const outerX = Math.abs(radiusX);
  const outerY = Math.abs(radiusY);
  const innerX = outerX * 0.45;
  const innerY = outerY * 0.45;

  context.beginPath();
  for (let pointIndex = 0; pointIndex < 10; pointIndex += 1) {
    const angle = (-Math.PI / 2) + (pointIndex * Math.PI / 5);
    const radiusForPoint = pointIndex % 2 === 0
      ? { x: outerX, y: outerY }
      : { x: innerX, y: innerY };
    const pointX = centerX + (Math.cos(angle) * radiusForPoint.x);
    const pointY = centerY + (Math.sin(angle) * radiusForPoint.y);

    if (pointIndex === 0) {
      context.moveTo(pointX, pointY);
    } else {
      context.lineTo(pointX, pointY);
    }
  }

  context.closePath();
  context.stroke();
}

function escapeHtml(value) {
  return String(value)
    .replaceAll("&", "&amp;")
    .replaceAll("<", "&lt;")
    .replaceAll(">", "&gt;")
    .replaceAll("\"", "&quot;")
    .replaceAll("'", "&#39;");
}

function formatDate(value) {
  return new Intl.DateTimeFormat(undefined, { month: "short", day: "numeric" }).format(new Date(value));
}

function slugify(value) {
  return value.toLowerCase().replace(/[^a-z0-9]+/g, "-").replace(/(^-|-$)/g, "");
}

function normalizeNickname(value) {
  return String(value || "").trim().toLowerCase();
}
