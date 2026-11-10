import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { conversionSummary, fixedNumber, usageText } from './fieldTypes.js';

describe('field type conversion helpers', () => {
  it('pads formula results to the chosen decimals only', () => {
    assert.equal(fixedNumber({ type: 'formula', decimals: 2 }, 3.1), '3.10');
    assert.equal(fixedNumber({ type: 'formula', decimals: 0 }, 2.5), '3');
    assert.equal(fixedNumber({ type: 'formula', decimals: null }, 3.333), '3.333');
    assert.equal(fixedNumber({ type: 'number', decimals: 2 }, 3.1), '3.1');
    assert.equal(fixedNumber({ type: 'formula', decimals: 2 }, null), '');
  });

  it('names what uses the field', () => {
    assert.equal(usageText([{ kind: 'formula', name: '小計' }, { kind: 'view', name: '本月' }, { kind: 'form', name: '訂單' }]),
      '計算欄「小計」、檢視「本月」、表單版面用到這欄，不能改類型。');
  });

  it('summarises a dry run in one line', () => {
    assert.equal(conversionSummary({ total: 3, failed: 1, samples: ['很多'], options: [], requiredDropped: true }, 'number'),
      '2 筆可轉成數字；1 筆轉不過去會清空（很多）；這欄改為選填');
    assert.equal(conversionSummary({ total: 0, failed: 0, samples: [], options: [], requiredDropped: false }, 'date'), '目前沒有資料，直接改成日期');
    assert.equal(conversionSummary({ total: 3, failed: 0, samples: [], options: ['處理中', '完成'], requiredDropped: false }, 'singleSelect'),
      '會建立 2 個選項：處理中、完成');
  });
});
