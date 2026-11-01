// 試算表格線的純邏輯：不碰 DOM、不發請求，讓 DataGrid.vue 只負責畫面與事件。

/** 可以在格子裡直接編輯的型別。Link 用搜尋選單，其餘用輸入框或下拉。 */
export const cellEditableTypes = ['text', 'number', 'date', 'singleSelect', 'link'];

/** 第一版貼上支援的型別。 */
export const pasteTypes = ['text', 'number', 'date', 'singleSelect'];

/** 後端批次 API 的上限，前端先擋，避免送出才失敗。 */
export const MAX_BATCH_ROWS = 200;

export function isComputed(field) {
  return field?.type === 'lookup' || field?.type === 'formula';
}

export function isCellEditable(field) {
  return cellEditableTypes.includes(field?.type);
}

/**
 * 解析 Excel／Google 試算表複製出來的 TSV。
 * 支援以雙引號包住、內含 Tab 或換行的儲存格，以及 "" 代表一個引號。
 */
export function parseClipboard(text) {
  const source = String(text ?? '').replace(/\r\n?/g, '\n');
  const rows = [];
  let row = [];
  let cell = '';
  let quoted = false;
  for (let index = 0; index < source.length; index++) {
    const char = source[index];
    if (quoted) {
      if (char === '"' && source[index + 1] === '"') {
        cell += '"';
        index++;
      } else if (char === '"') {
        quoted = false;
      } else {
        cell += char;
      }
    } else if (char === '"' && cell === '') {
      quoted = true;
    } else if (char === '\t') {
      row.push(cell);
      cell = '';
    } else if (char === '\n') {
      row.push(cell);
      rows.push(row);
      row = [];
      cell = '';
    } else {
      cell += char;
    }
  }
  if (cell !== '' || row.length) {
    row.push(cell);
    rows.push(row);
  }
  return rows;
}

function normalizeDate(text) {
  const match = /^(\d{4})[-/.](\d{1,2})[-/.](\d{1,2})$/.exec(text);
  if (!match) return null;
  const [, year, month, day] = match;
  const iso = `${year}-${month.padStart(2, '0')}-${day.padStart(2, '0')}`;
  const date = new Date(`${iso}T00:00:00Z`);
  if (Number.isNaN(date.getTime()) || date.toISOString().slice(0, 10) !== iso) return null;
  return iso;
}

/**
 * 把使用者輸入（打字或貼上）轉成要送給後端的 JSON 值。
 * 空字串代表清空；必填與否由後端最終判斷，這裡只先提示。
 */
export function parseCellInput(field, raw) {
  const text = raw == null ? '' : String(raw).trim();
  if (!text) {
    if (field.required) return { value: null, error: `請填寫${field.label}` };
    return { value: null };
  }
  switch (field.type) {
    case 'text':
      return { value: text };
    case 'number': {
      const cleaned = text.replace(/,/g, '');
      if (!/^-?\d+(\.\d+)?$/.test(cleaned)) return { error: `${field.label}必須是數字` };
      const number = Number(cleaned);
      if (Math.abs(number) > Number.MAX_SAFE_INTEGER) return { error: `${field.label}的數字太大` };
      if (field.numberMode === 'integer' && !Number.isInteger(number)) return { error: `${field.label}必須是整數` };
      return { value: number };
    }
    case 'date': {
      const iso = normalizeDate(text);
      return iso ? { value: iso } : { error: `${field.label}必須是日期，例如 2026-10-30` };
    }
    case 'singleSelect': {
      const lowered = text.toLowerCase();
      const option = (field.options || []).find(item =>
        item.isActive && (item.label.toLowerCase() === lowered || item.value.toLowerCase() === lowered));
      return option ? { value: option.value } : { error: `「${text}」不是${field.label}的選項` };
    }
    case 'link':
      return /^[0-9a-f-]{36}$/i.test(text) ? { value: text.toLowerCase() } : { error: `${field.label}請從清單選擇` };
    default:
      return { error: `${field.label}由系統計算，不能直接填寫` };
  }
}

/**
 * 依目前選取格，把剪貼簿矩形對應到欄位與資料列。
 * 超出現有列的部分變成新資料；超出右側欄位的部分捨棄並回報。
 */
export function buildPastePlan({ fields, records, startRow, startCol, matrix }) {
  const width = Math.max(0, ...matrix.map(row => row.length));
  const usableColumns = Math.min(width, fields.length - startCol);
  const plan = {
    rows: [],
    columns: fields.slice(startCol, startCol + usableColumns),
    droppedColumns: width - usableColumns,
    tooManyRows: matrix.length > MAX_BATCH_ROWS,
    errorCount: 0,
  };
  for (let offset = 0; offset < Math.min(matrix.length, MAX_BATCH_ROWS); offset++) {
    const record = records[startRow + offset] ?? null;
    const row = { offset, record, cells: [], data: {} };
    for (let column = 0; column < usableColumns; column++) {
      const field = fields[startCol + column];
      const raw = matrix[offset][column] ?? '';
      const cell = { field, raw, value: null, error: '' };
      if (!pasteTypes.includes(field.type)) {
        cell.error = isComputed(field) ? '系統計算欄位，不能貼上' : '此型別第一版不支援貼上';
      } else {
        const parsed = parseCellInput(field, raw);
        if (parsed.error) cell.error = parsed.error;
        else {
          cell.value = parsed.value;
          if (record || parsed.value !== null) row.data[field.fieldKey] = parsed.value;
        }
      }
      if (cell.error) plan.errorCount++;
      row.cells.push(cell);
    }
    plan.rows.push(row);
  }
  return plan;
}

/** 貼上計畫轉成批次 API 的 operations。 */
export function planToOperations(plan) {
  return plan.rows.map(row => row.record
    ? { recordId: row.record.id, expectedVersion: row.record.version, data: row.data }
    : { data: row.data });
}

/** 把後端 rows[].errors 合併回貼上計畫，讓預覽顯示在對應格子。 */
export function applyServerErrors(plan, rows) {
  let unmatched = [];
  for (const rowError of rows || []) {
    const row = plan.rows[rowError.index];
    if (!row) continue;
    for (const error of rowError.errors || []) {
      const cell = row.cells.find(item => item.field.fieldKey === error.fieldKey);
      if (cell && !cell.error) {
        cell.error = error.message;
        plan.errorCount++;
      } else if (!cell) {
        unmatched = [...unmatched, { offset: row.offset, message: error.message }];
      }
    }
  }
  plan.rowMessages = unmatched;
  return plan;
}

/** 方向鍵、Tab、Enter 移動選取。rowCount 含底部新增列。 */
export function moveSelection(selection, direction, rowCount, colCount) {
  let { row, col } = selection;
  if (direction === 'up') row = Math.max(0, row - 1);
  if (direction === 'down') row = Math.min(rowCount - 1, row + 1);
  if (direction === 'left') col = Math.max(0, col - 1);
  if (direction === 'right') col = Math.min(colCount - 1, col + 1);
  if (direction === 'next') {
    if (col < colCount - 1) col++;
    else if (row < rowCount - 1) { row++; col = 0; }
  }
  if (direction === 'previous') {
    if (col > 0) col--;
    else if (row > 0) { row--; col = colCount - 1; }
  }
  return { row, col };
}

/** 從 col 往後（或往前）找下一個可編輯欄；找不到回傳 -1。 */
export function nextEditableColumn(fields, col, step = 1) {
  for (let index = col + step; index >= 0 && index < fields.length; index += step) {
    if (isCellEditable(fields[index])) return index;
  }
  return -1;
}

/**
 * 同一筆 Record 的儲存依序執行，每次都用上一個成功回應的 Version。
 * remember() 只接受版本不比手上舊的資料，避免慢回來的列表覆蓋剛存好的值。
 */
export function createSaveQueue(send) {
  const tails = new Map();
  const latest = new Map();

  function remember(record) {
    const current = latest.get(record.id);
    if (!current || current.version <= record.version) latest.set(record.id, record);
    return latest.get(record.id);
  }

  function save(recordId, patch) {
    const previous = tails.get(recordId) || Promise.resolve();
    const run = previous.catch(() => {}).then(async () => {
      const base = latest.get(recordId);
      if (!base) throw new Error('找不到這筆資料，請重新整理。');
      return remember(await send(recordId, patch, base.version));
    });
    tails.set(recordId, run);
    run.catch(() => {}).finally(() => {
      if (tails.get(recordId) === run) tails.delete(recordId);
    });
    return run;
  }

  return {
    remember,
    save,
    latest: recordId => latest.get(recordId),
    isSaving: recordId => tails.has(recordId),
    forget: recordId => latest.delete(recordId),
  };
}

/** 必填但草稿還沒填的欄位。 */
export function missingRequired(fields, draft) {
  return fields.filter(field =>
    field.isActive && field.required && !isComputed(field) &&
    (draft[field.fieldKey] == null || draft[field.fieldKey] === ''));
}
