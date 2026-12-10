# KnockBox STOVE 상품 설명 HTML 생성기.
# 색·글자 크기·여백 단계를 한곳에서 관리해 stove_description.html을 만든다.
# 실행: python docs/team/store_page/build_description.py
import os
import sys

OUT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(os.path.abspath(__file__)), "stove_description.html")

# 색: 배경 2단계, 글자 3단계, 구분선 1개, 강조 1개(제목 한 단어)
BG, RAISED, LINE = "#15171c", "#1d2027", "#2c3038"
T1, T2, T3 = "#ececec", "#a6abb5", "#8b909a"
GOLD = "#ffd466"

# 크기 단계(px): 글자 12·14·16·20·24·30 / 여백 4·8·12·16·24·32·48·64 / 둥글기 8 / 굵기 400·700
# 정렬: 제목·문단·이미지·표 모두 가운데 정렬(2026-12-11 사용자 결정)
H1 = f"margin:0 0 12px;padding:0;font-size:30px;font-weight:700;line-height:1.25;color:{T1};text-align:center;"
H2 = f"margin:0 0 8px;padding:0;font-size:24px;font-weight:700;line-height:1.25;color:{T1};text-align:center;"
P = f"margin:0 auto 16px;max-width:640px;font-size:16px;font-weight:400;line-height:1.6;color:{T2};text-align:center;"
CAP = f"margin:8px 0 0;font-size:14px;line-height:1.5;color:{T3};text-align:center;"
# 이미지 폭은 사용자가 STOVE에서 대표 이미지에 맞춘 570px로 통일합니다. 좁은 화면에서는 화면 폭에 맞춰 줄어듭니다.
MEDIA = f"display:block;width:570px;max-width:100%;height:auto;margin:0 auto;border-radius:8px;background-color:{RAISED};"
SEC = "padding:64px 24px 0;text-align:center;"

# STOVE에 올린 이미지 주소. 다시 올리면 여기만 바꿉니다. 비어 있으면 파일 이름이 들어갑니다.
CDN = "https://d2x8kymwjom7h7.cloudfront.net/live/application_no/SGS0104044/studio/"
SRC = {
    "KB_D01": CDN + "KB_D01_hero_loop_ts_1796929329204.gif",
    "KB_D02": CDN + "KB_D02_grab_throw_wall_ts_1796929367243.gif",
    "KB_D03": CDN + "KB_D03_headbutt_charge_ts_1796929380265.gif",
    "KB_D04": CDN + "KB_D04_debris_rethrow_ts_1796929396064.gif",
    "KB_D05": CDN + "KB_D05_monolith_pick_ts_1796929410483.gif",
    "KB_D07": CDN + "KB_D07_combo_sweep_meteor_ts_1796929422001.gif",
    "KB_D08": CDN + "KB_D08_combo_pierce_blink_ts_1796929853363.gif",
    "KB_D10": CDN + "KB_D10_practice_checklist_ts_1796929460269.jpg",
}


def img(slot, src, alt):
    return f'<img data-slot="{slot}" src="{SRC.get(slot) or src}" alt="{alt}" style="{MEDIA}">'


def section(title, paras, media="", caption=None):
    last = P if media else P.replace("margin:0 0 16px", "margin:0")  # 글만 있는 구획은 마지막 문단 아래 여백 없음
    body = "".join(f'<p style="{last if i == len(paras) - 1 else P}">{t}</p>' for i, t in enumerate(paras))
    cap = f'<p style="{CAP}">{caption}</p>' if caption else ""
    return f'<div style="{SEC}">\n<h2 style="{H2}">{title}</h2>\n{body}\n{media}{cap}\n</div>\n'


def rows(items, max_w=560):
    # 가운데에 모인 표: 항목 이름은 오른쪽, 내용은 왼쪽으로 붙여 두 열의 경계가 화면 가운데에 옵니다.
    out = []
    for i, (k, v) in enumerate(items):
        line = f"border-bottom:1px solid {LINE};" if i < len(items) - 1 else ""
        out.append(
            f'<tr><td style="width:50%;padding:12px 12px 12px 0;border:0;{line}vertical-align:top;text-align:right;font-size:14px;line-height:1.5;color:{T3};">{k}</td>'
            f'<td style="width:50%;padding:12px 0 12px 12px;border:0;{line}vertical-align:top;text-align:left;font-size:16px;line-height:1.5;color:{T1};">{v}</td></tr>')
    return (f'<table style="width:100%;max-width:{max_w}px;border-collapse:collapse;border:0;margin:0 auto;">\n<tbody>\n'
            + "\n".join(out) + "\n</tbody>\n</table>")


html = []
html.append(f'<div style="max-width:812px;margin:0 auto;padding:0 0 48px;background-color:{BG};color:{T1};'
            f'border-radius:8px;overflow:hidden;font-size:16px;line-height:1.6;word-break:keep-all;overflow-wrap:break-word;">\n')

# 첫 화면: 제목 → 소개 → 대표 영상 → 잡고·던지고·부숴라
html.append(f'<div style="padding:32px 24px 0;">\n'
            f'<h2 style="{H1}">잡고, 던지고, <span style="color:{GOLD};">부숴라!</span></h2>\n'
            f'<p style="{P.replace("margin:0 0 16px", "margin:0 0 24px")}">KnockBox는 눈에 보이는 걸 집어 던지며 싸우는 2D 1대1 대전 게임입니다. 서로를 붙잡아 던지고 몸통박치기로 난장판을 만드세요. 벽이 부서져 떨어진 파편도 주워 상대에게 던질 수 있습니다.</p>\n'
            + img("KB_D01", "KB_D01_hero_loop.gif", "금색 플레이어가 보라 플레이어를 던지자 상자 더미가 기울고 부서진 조각이 흩어지는 장면")
            + "\n</div>\n")

beats = [("잡고", "마우스 왼쪽으로 가까운 상대를 붙잡습니다."),
         ("던지고", "커서 쪽으로 던져 벽과 바닥에 부딪히게 합니다."),
         ("부숴라!", "부딪힌 벽이 무너지고 파편이 떨어집니다.")]
cols = "".join(
    f'<div style="flex:1 1 160px;min-width:0;text-align:center;">'
    f'<p style="margin:0 0 4px;font-size:20px;font-weight:700;line-height:1.25;color:{T1};">{k}</p>'
    f'<p style="margin:0;font-size:14px;line-height:1.5;color:{T2};">{v}</p></div>'
    for k, v in beats)
html.append(f'<div style="display:flex;flex-wrap:wrap;gap:24px;margin:24px 24px 0;padding:24px 0 0;border-top:1px solid {LINE};">{cols}</div>\n')

html.append(section("잡기와 던지기", [
    "마우스 왼쪽으로 상대를 붙잡은 뒤 한 번 더 누르면 커서 쪽으로 던집니다. 상대를 벽, 바닥, 천장에 집어 던져 큰 피해를 입히세요. 얇은 벽은 그대로 뚫립니다."],
    img("KB_D02", "KB_D02_grab_throw_wall.gif", "금색 플레이어가 보라 플레이어를 붙잡아 던지자 벽이 부서지는 장면")))

html.append(section("몸통박치기", [
    "기를 모아서 직접 벽을 뚫어 보세요. 상대방을 들이박아 피해를 줄 수도 있습니다.",
    "돌진해 오는 상대는 점프로 피하거나 타이밍을 맞춰 잡을 수 있습니다."],
    img("KB_D03", "KB_D03_headbutt_charge.gif", "금색이 몸통박치기를 3단까지 충전해 기둥을 뚫고, 다음 돌진을 보라가 타이밍에 맞춰 받아 잡는 장면")))

html.append(section("부서진 벽과 파편", [
    "상대방을 던져 벽을 부수면 파편이 생깁니다. 파편을 집어 자신을 던진 상대에게 복수해 보세요."],
    img("KB_D04", "KB_D04_debris_rethrow.gif", "벽에 던져진 보라 플레이어가 떨어진 파편을 집어 들고 금색 플레이어에게 되던져 맞히는 장면")))

html.append(section("게임 목표", [
    "상대를 KO시키면 라운드에서 이깁니다. 라운드 2승으로 한 세트를 따고 5세트를 먼저 따면 경기에서 승리합니다."]))

html.append(section("증강체 선택", [
    "세트에서 패배한 플레이어는 다음 세트에 사용할 증강체를 고릅니다. 솟아오른 비석 세 개 중 하나를 골라 내리찍으면 증강체를 얻습니다. 경기 시작 전에는 두 플레이어가 하나씩 고르고 시작합니다."],
    img("KB_D05", "KB_D05_monolith_pick.gif", "비석 세 개가 솟아오르고 보라 플레이어가 하나에 올라 내리찍어 관통 투척을 얻는 장면")))

html.append(
    f'<div style="{SEC}">\n<h2 style="{H2}">증강체 조합</h2>\n'
    f'<p style="{P}">여러 가지 증강체를 조합해 자신만의 플레이를 만드세요.</p>\n'
    + img("KB_D07", "KB_D07_combo_sweep_meteor.gif", "싹쓸이 잡기로 상대와 파편을 함께 던져 유성화 폭발이 연달아 터지는 장면")
    + f'<p style="{CAP}">싹쓸이 잡기 + 유성화</p>\n<div style="height:24px;"></div>\n'
    + img("KB_D08", "KB_D08_combo_pierce_blink.gif", "관통 투척으로 던진 상대가 벽을 뚫고 날아가고, 던진 플레이어가 투척 점멸로 벽까지 이동하는 장면")
    + f'<p style="{CAP}">관통 투척 + 투척 점멸</p>\n</div>\n')

html.append(section("연습 모드", [
    "튜토리얼 체크리스트는 기본 조작, 몸통박치기, 잡기와 던지기, 지형 파괴와 파편, 봇과 대결의 다섯 단계입니다. 연습 봇의 난이도는 쉬움, 보통, 어려움 중에서 고릅니다. 연습은 인터넷 연결 없이도 됩니다."],
    img("KB_D10", "KB_D10_practice_checklist.jpg", "이동과 점프를 마친 금색 플레이어가 보통 난이도 연습 봇을 붙잡고, 왼쪽 위에는 기본 조작 체크리스트가 펼쳐진 모습")))

# 아래 정보 영역: 큰 구획 구분선 1개 후 특징 · 조작 · 안내
features = ["상대를 잡아 던지거나 몸통박치기로 공격하기", "부서진 벽에서 떨어진 파편을 주워 던지기",
            "역전 기회를 주는 증강체 선택, 현재 데모에서 8종 구현"]
feat_rows = "".join(f'<p style="margin:0 0 8px;font-size:16px;line-height:1.5;color:{T1};text-align:center;">{f}</p>' for f in features)
html.append(f'<div style="margin:64px 24px 0;padding:48px 0 0;border-top:1px solid {LINE};">\n'
            f'<h2 style="{H2.replace("margin:0 0 8px", "margin:0 0 16px")}">주요 특징</h2>\n'
            f'{feat_rows}\n</div>\n')

controls = [("이동", "A / D"), ("점프", "Space, 공중에서 다시 누르면 이단 점프"), ("벽 타기", "벽에 붙은 채 W"),
            ("조준", "마우스 커서"), ("잡기", "마우스 왼쪽"), ("던지기", "잡은 상태에서 마우스 왼쪽"),
            ("돌진 받아 잡기", "돌진해 오는 상대에 맞춰 마우스 왼쪽 떼기"), ("몸통박치기", "마우스 오른쪽 누른 뒤 떼기, 오래 누를수록 강함"),
            ("파편 줍기, 던지기", "파편 옆에서 마우스 왼쪽"), ("준비, 재대결", "R"), ("메뉴", "Esc")]
html.append(f'<div style="padding:48px 24px 0;">\n<h2 style="{H2.replace("margin:0 0 8px", "margin:0 0 16px")}">조작 방법</h2>\n{rows(controls)}\n</div>\n')

info = [("온라인 대전", "8자리 방 코드로 참가. 자동 매칭 없음. 두 사람 모두 같은 버전과 인터넷 연결 필요"),
        ("조작 장치", "키보드와 마우스. 게임패드와 키 변경 미지원"),
        ("언어", "한국어, 영어, 일본어, 중국어 간체. 증강체 설명은 한국어로만 표시"),
        ("개발 단계", "개발 중인 데모. 수치와 문구는 업데이트 시 변경 가능")]
html.append(f'<div style="padding:48px 24px 0;">\n<h2 style="{H2.replace("margin:0 0 8px", "margin:0 0 16px")}">플레이 전 확인</h2>\n{rows(info)}\n'
            f'<p style="margin:24px 0 0;font-size:12px;line-height:1.5;color:{T3};text-align:center;">화면과 움직이는 이미지는 모두 개발 중인 0.3.0 버전의 실제 게임 화면입니다. Team WOMBAT</p>\n</div>\n')

html.append("</div>\n")
open(OUT, "w", encoding="utf-8", newline="\n").write("".join(html))
print(len("".join(html)))
