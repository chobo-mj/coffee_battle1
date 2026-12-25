// 웹소켓 연결. 끊기면 0.25~2초 간격으로 다시 붙고, 붙을 때마다 서버가 전체 상태를 새로 보낸다.
const ERRORS = {
  INVALID_CODE: "링크가 맞지 않아요. 아래에 이름을 넣고 들어와 주세요.",
  SLOT_TAKEN: "이미 다른 화면에서 쓰고 있는 링크예요.",
  NOT_PLAYING: "이번 판 명단에 들어 있지 않아요. 방장에게 말해 주세요.",
  SPECTATORS_FULL: "관전 자리가 꽉 찼어요.",
  EXPIRED: "접속이 만료됐어요. 이름을 다시 넣어 주세요.",
  BAD_NAME: "이름은 1~20자로 넣어 주세요.",
  NAME_TAKEN: "이미 접속 중인 이름이에요. 다른 이름을 쓰거나 방장에게 말해 주세요.",
  ROOM_LOCKED: "지금 경기 중이에요. 이번 판이 끝나면 들어올 수 있어요.",
  ROOM_FULL: "자리가 꽉 찼어요. (최대 50명)",
  REMOVED: "방장이 접속을 해제했어요.",
  REPLACED: "다른 창에서 이어서 접속했어요. 이 창은 닫아도 돼요.",
  PROTOCOL_MISMATCH: "화면이 예전 버전이에요. 새로고침(F5)해 주세요.",
  TOO_MANY_TRIES: "너무 많이 틀렸어요. 1분 뒤에 다시 시도해 주세요.",
};

export class Net {
  constructor(on) { this.on = on; this.rtt = -1; this.tries = 0; setInterval(() => this.ping(), 2000); }

  connect(credentials) {
    this.credentials = credentials;
    this.stopped = false;
    if (this.ws?.readyState < 2) return;   // 들어가기를 연달아 눌러도 연결은 하나만 쓴다
    const ws = this.ws = new WebSocket(`${location.protocol === "https:" ? "wss" : "ws"}://${location.host}/ws`);
    ws.binaryType = "arraybuffer";
    ws.onopen = () => this.send({ type: "hello", v: 1, ...this.credentials });
    ws.onmessage = e => {
      if (typeof e.data !== "string") return this.on.snapshot?.(new DataView(e.data));
      const m = JSON.parse(e.data);
      if (m.type === "pong") { this.rtt = Math.round(performance.now() - m.t); return; }
      if (m.type === "error") { this.stopped = true; ws.close(); this.on.refused?.(m.code, ERRORS[m.code] ?? m.code); return; }
      if (m.type === "closed") this.ended = true;
      if (m.type === "welcome") {
        this.tries = 0;
        this.ended = false;
        if (m.token) this.credentials = { token: m.token };
        this.on.online?.(true);
        this.ping();
      }
      this.on[m.type]?.(m);
    };
    ws.onclose = () => {
      if (this.ws !== ws || this.stopped) return;
      this.rtt = -1;
      this.on.online?.(false, this.ended ? "방장이 서버를 종료했어요." : "연결이 끊겼어요. 다시 연결하는 중… (경기 중에는 자동 플레이가 대신해요)");
      const wait = [250, 500, 1000, 2000][Math.min(this.tries++, 3)] + Math.random() * 200;
      setTimeout(() => this.ws === ws && this.connect(this.credentials), wait);
    };
  }

  send(m) { if (this.ws?.readyState === 1) this.ws.send(JSON.stringify(m)); }
  ping() { this.send({ type: "ping", t: performance.now(), rtt: this.rtt }); }
}
