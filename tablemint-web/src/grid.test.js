import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import {
  applyServerErrors,
  buildPastePlan,
  createSaveQueue,
  missingRequired,
  moveSelection,
  nextEditableColumn,
  parseCellInput,
  parseClipboard,
  planToOperations,
} from './grid.js';

const name = { fieldKey: 'name', label: '名稱', type: 'text', required: true, isActive: true };
const qty = { fieldKey: 'qty', label: '數量', type: 'number', numberMode: 'integer', required: false, isActive: true };
const due = { fieldKey: 'due', label: '到期', type: 'date', required: false, isActive: true };
const status = {
  fieldKey: 'status', label: '狀態', type: 'singleSelect', required: false, isActive: true,
  options: [{ value: 'open', label: '進行中', isActive: true }, { value: 'old', label: '舊選項', isActive: false }],
};
const total = { fieldKey: 'total', label: '小計', type: 'formula', required: false, isActive: true };

describe('parseClipboard', () => {
  it('splits Excel TSV into a rectangle and drops the trailing newline', () => {
    assert.deepEqual(parseClipboard('a\tb\r\nc\td\r\n'), [['a', 'b'], ['c', 'd']]);
  });

  it('keeps tabs, newlines and escaped quotes inside quoted cells', () => {
    assert.deepEqual(parseClipboard('"x\ty"\t"line1\nline2"\t"say ""hi"""'), [['x\ty', 'line1\nline2', 'say "hi"']]);
  });

  it('keeps empty cells', () => {
    assert.deepEqual(parseClipboard('a\t\tc'), [['a', '', 'c']]);
  });
});

describe('parseCellInput', () => {
  it('parses numbers with thousand separators and rejects text', () => {
    assert.deepEqual(parseCellInput(qty, '1,234'), { value: 1234 });
    assert.ok(parseCellInput(qty, '12a').error);
    assert.ok(parseCellInput(qty, '1.5').error);
  });

  it('normalizes slash dates and rejects impossible dates', () => {
    assert.deepEqual(parseCellInput(due, '2026/1/5'), { value: '2026-01-05' });
    assert.ok(parseCellInput(due, '2026-02-30').error);
  });

  it('matches single select by label or value but not inactive options', () => {
    assert.deepEqual(parseCellInput(status, '進行中'), { value: 'open' });
    assert.deepEqual(parseCellInput(status, 'OPEN'), { value: 'open' });
    assert.ok(parseCellInput(status, '舊選項').error);
  });

  it('flags empty required values and clears optional ones', () => {
    assert.ok(parseCellInput(name, ' ').error);
    assert.deepEqual(parseCellInput(qty, ''), { value: null });
  });
});

describe('buildPastePlan', () => {
  const fields = [name, qty, total, due];
  const records = [{ id: 'r1', version: 3, data: { name: 'A' } }];

  it('maps the matrix from the selected cell, updating existing rows and creating new ones', () => {
    const plan = buildPastePlan({ fields, records, startRow: 0, startCol: 0, matrix: [['甲', '2'], ['乙', '']] });
    assert.equal(plan.errorCount, 0);
    assert.deepEqual(planToOperations(plan), [
      { recordId: 'r1', expectedVersion: 3, data: { name: '甲', qty: 2 } },
      { data: { name: '乙' } },
    ]);
  });

  it('marks computed and unsupported columns and counts dropped columns', () => {
    const plan = buildPastePlan({ fields, records, startRow: 0, startCol: 1, matrix: [['1', '9', '2026-01-01', 'x']] });
    assert.equal(plan.droppedColumns, 1);
    assert.equal(plan.rows[0].cells[1].error, '系統計算欄位，不能貼上');
    assert.equal(plan.errorCount, 1);
  });

  it('merges server row errors into the matching cell', () => {
    const plan = buildPastePlan({ fields, records: [], startRow: 0, startCol: 1, matrix: [['1']] });
    applyServerErrors(plan, [{ index: 0, errors: [{ fieldKey: 'name', message: '名稱必填' }, { fieldKey: 'qty', message: '太大' }] }]);
    assert.equal(plan.rows[0].cells[0].error, '太大');
    assert.deepEqual(plan.rowMessages, [{ offset: 0, message: '名稱必填' }]);
  });
});

describe('selection helpers', () => {
  it('wraps Tab to the next row and clamps arrows', () => {
    assert.deepEqual(moveSelection({ row: 0, col: 2 }, 'next', 2, 3), { row: 1, col: 0 });
    assert.deepEqual(moveSelection({ row: 0, col: 0 }, 'up', 2, 3), { row: 0, col: 0 });
    assert.deepEqual(moveSelection({ row: 1, col: 0 }, 'previous', 2, 3), { row: 0, col: 2 });
  });

  it('skips computed columns when looking for the next editable cell', () => {
    assert.equal(nextEditableColumn([name, total, qty], 0), 2);
    assert.equal(nextEditableColumn([name, total], 0), -1);
  });

  it('lists required fields still missing in a draft row', () => {
    assert.deepEqual(missingRequired([name, qty, total], { qty: 1 }).map(field => field.fieldKey), ['name']);
  });
});

describe('createSaveQueue', () => {
  it('runs saves for one record in order and uses the latest version each time', async () => {
    const sent = [];
    let release;
    const gate = new Promise(resolve => { release = resolve; });
    const queue = createSaveQueue(async (id, patch, version) => {
      sent.push({ patch, version });
      if (sent.length === 1) await gate;
      return { id, version: version + 1, data: patch };
    });
    queue.remember({ id: 'r1', version: 1, data: {} });
    const first = queue.save('r1', { a: 1 });
    const second = queue.save('r1', { a: 2 });
    release();
    await Promise.all([first, second]);
    assert.deepEqual(sent.map(item => item.version), [1, 2]);
    assert.equal(queue.latest('r1').version, 3);
  });

  it('ignores an older copy that arrives after a newer save', () => {
    const queue = createSaveQueue(async () => ({}));
    queue.remember({ id: 'r1', version: 5, data: { a: 'new' } });
    const kept = queue.remember({ id: 'r1', version: 4, data: { a: 'stale' } });
    assert.equal(kept.data.a, 'new');
  });

  it('keeps going after a failed save so the next edit can still be sent', async () => {
    let calls = 0;
    const queue = createSaveQueue(async (id, patch, version) => {
      calls++;
      if (calls === 1) throw Object.assign(new Error('conflict'), { status: 409 });
      return { id, version: version + 1, data: patch };
    });
    queue.remember({ id: 'r1', version: 1, data: {} });
    await assert.rejects(queue.save('r1', { a: 1 }));
    const saved = await queue.save('r1', { a: 2 });
    assert.equal(saved.version, 2);
  });
});
