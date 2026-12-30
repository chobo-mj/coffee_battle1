// VSEM의 좌표는 종이 한 변이 1000이다. 실제 길이와 점수는 서버가 돌려준다.
export const distanceLabel = nm => nm === 1000 ? "1 µm" : nm + " nm";

export function paintScale(g, { drawHeight, divisor, scaleNm, tiltDegrees }, hideTicks) {
  const width = 1000 / divisor, half = width / 2, center = 944 - half, y = 873;
  g.save();
  g.fillStyle = "#173e3c";
  g.fillRect(0, drawHeight, 1000, 1000 - drawHeight);
  // 금지 영역은 색 외에도 빗금과 자물쇠로 구분한다.
  g.fillStyle = "#517871";
  for (let x = 0; x < 1000; x += 28) {
    g.beginPath();
    g.moveTo(x, drawHeight + 15); g.lineTo(x + 12, drawHeight);
    g.lineTo(x + 25, drawHeight); g.lineTo(x + 13, drawHeight + 15); g.fill();
  }
  g.strokeStyle = g.fillStyle = "#bee0d0";
  g.lineWidth = 5;
  g.beginPath(); g.arc(66, y - 6, 10, Math.PI, 0); g.stroke();
  g.beginPath(); g.roundRect(49, y - 6, 34, 25, 5); g.fill();
  g.font = '37px Jua, "Malgun Gothic", sans-serif';
  g.fillText("그리기 금지", 101, y + 16);

  // 중심을 기준으로 H와 보조눈금을 함께 회전한다. 캔버스에 투영된 가로폭 대신 막대 자체의 길이를 유지한다.
  g.save();
  g.translate(center, y);
  g.rotate(tiltDegrees * Math.PI / 180);
  g.strokeStyle = "#fff9e8";
  g.lineWidth = 7;
  g.beginPath();
  g.moveTo(-half, 0); g.lineTo(half, 0);
  for (const x of [-half, half]) { g.moveTo(x, -34); g.lineTo(x, 34); }
  g.stroke();
  if (!hideTicks) {
    g.lineWidth = 4;
    g.beginPath();
    for (let i = 1; i < 10; i++) {
      const x = -half + width * i / 10, h = i === 5 ? 25 : 15;
      g.moveTo(x, -h); g.lineTo(x, h);
    }
    g.stroke();
  }
  g.restore();
  g.fillStyle = "#ffda70";
  g.textAlign = "center";
  g.font = '52px Jua, "Malgun Gothic", sans-serif';
  g.fillText(distanceLabel(scaleNm), center, y - 78);
  g.restore();
}

export function paintSegment(g, stroke, hide) {
  if (!stroke?.length) return;
  g.fillStyle = "#e85438";
  g.strokeStyle = "#4a2c20";
  if (stroke.length > 1 && !hide) {
    g.lineWidth = 6;
    g.beginPath(); g.moveTo(...stroke[0]); g.lineTo(...stroke[1]); g.stroke();
  }
  for (const p of hide ? [stroke[0]] : stroke) {
    g.beginPath(); g.arc(...p, 8, 0, 2 * Math.PI); g.fill();
  }
}
