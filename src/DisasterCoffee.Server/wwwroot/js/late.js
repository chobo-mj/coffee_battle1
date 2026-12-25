// 경기 상황이 0.25초 넘게 오지 않으면 알린다. 화면이 멈춘 까닭이 게임이 아니라 연결이라는 것을 알 수 있어야 한다.
const LATE = 250, KEEP = 700;   // 번쩍하고 사라지면 읽을 수 없으므로 잠시 남겨 둔다.

export function lateNotice(root) {
  const box = document.createElement("div");
  box.className = "late";
  box.role = "status";
  box.textContent = "연결 지연… 화면이 멈춰도 경기는 계속돼요";
  box.hidden = true;
  root.append(box);
  let last = 0, until = 0;
  return {
    arrived() { last = performance.now(); },
    /** @param expected 지금 경기 상황이 계속 와야 하는 때인가 */
    update(expected) {
      const now = performance.now();
      if (expected && now - last > LATE) until = now + KEEP;
      box.hidden = !expected || now >= until;
    },
    hide() { until = 0; box.hidden = true; },
  };
}
