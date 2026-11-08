<script setup>
import SidePanel from './SidePanel.vue';

// 使用說明：畫面上只留必要訊息，操作方式集中在這裡（像 Ragic 的說明頁）。目前涵蓋流程一～四。
defineEmits(['close']);
const kinds = [
  ['一般欄位', '文字、數字、日期、單選，自己填。', '白底'],
  ['連結', '選另一張表的一筆資料，例如訂單選客戶。點 ↗ 開啟那一筆。', '藍色膠囊'],
  ['自動帶入', '照著連結，把對方的欄位顯示過來，例如客戶電話。對方改了這裡跟著變。', '灰底'],
  ['計算欄', '用本筆的數字欄算出來，例如 數量 × 單價。', '灰底'],
  ['加總／筆數', '把子表格的數字加起來，或算有幾列。', '灰底'],
  ['子表格', '一筆資料底下的多列，例如訂單底下的明細。在上層的表單裡直接填。', '詳情裡的清單'],
];
</script>

<template>
  <SidePanel title="使用說明" @close="$emit('close')">
    <div class="help-panel">
      <section>
        <h3>表格操作</h3>
        <ul>
          <li>雙擊或按 Enter 編輯，Enter／Tab 儲存，Esc 取消。</li>
          <li>方向鍵移動；Ctrl+V 可一次貼上多格。</li>
          <li>最下面一列直接輸入就是新增，按 ✓ 或 Ctrl+Enter 建立。</li>
          <li>列首 ⤢ 打開整筆資料的表單；連結欄的 ▾ 可收起它帶入的欄位。</li>
        </ul>
      </section>

      <section>
        <h3>欄位種類</h3>
        <table class="table table-sm help-kinds">
          <thead><tr><th>種類</th><th>用途</th><th>看起來</th></tr></thead>
          <tbody>
            <tr v-for="[name, use, look] in kinds" :key="name"><th scope="row">{{ name }}</th><td>{{ use }}</td><td>{{ look }}</td></tr>
          </tbody>
        </table>
        <p>灰底欄位由系統算出，不能手改。</p>
      </section>

      <section>
        <h3>新增欄位</h3>
        <ul>
          <li><b>計算欄</b>：表頭最右「＋」→ 計算欄。表格上方出現 ƒx 列，點或拖綠色表頭放入欄位，按 × ÷ 等符號，每列會先試算，按 Enter 建立。改算式：該欄表頭「⋯」。</li>
          <li><b>連結</b>：「＋」→ 其他欄位 → 連結其他資料表，選表、勾要帶入的欄位，建立。</li>
          <li><b>子表格</b>：打開上層的一筆資料，表單下方「＋ 加子表格」。</li>
          <li><b>加總／筆數</b>：在上層表單的子表格裡，數字欄下方「Σ 加總」、標題旁「＋ 筆數欄」。</li>
        </ul>
      </section>

      <section>
        <h3>刪除與還原</h3>
        <ul>
          <li>刪除的資料進回收區：資料表右上「⋯」→ 回收區，可以還原。</li>
          <li>被別的資料連到時不能刪，提示會告訴你是哪張表，按「查看」打開。</li>
          <li>刪上層時，它的子表格資料一起進回收區；還原上層時一起回來。</li>
          <li>每筆資料的表單最下方有修改紀錄；系統自動重算的紀錄預設收起。</li>
        </ul>
      </section>

      <section>
        <h3>關聯圖</h3>
        <ul>
          <li>每張卡片是一張表。左邊是被選的一方（例如客戶），右邊是連過去的一方（例如訂單）。</li>
          <li>↗ 是連結欄，▤ 是子表格（綠色粗線），Σ 是加總或筆數。</li>
          <li>點卡片或連線，右側顯示說明，可開啟資料表或新增連結。</li>
        </ul>
      </section>
    </div>
  </SidePanel>
</template>
