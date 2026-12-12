import random

from epson_usb.status import build_st2

from inkreset_epc import status


def block(*elements):
    return build_st2(list(elements))


def test_et4800_wie_gemessen():
    st = status.parse(block((0x01, b"\x00"), (0x02, b"\x10"), (0x37, b"\x02\x02\x00\x00\x00"),
                            (0x40, b"TEST000001"), (0x0F, b"\x03\x01\x00\x69\x05\x00\x69")))
    assert st.valid and st.state == 0 and st.error == 0x10
    assert st.error_text == "Tintenkissen voll (Zähler übergelaufen)"
    assert [(b.index, b.state, b.reset_count) for b in st.boxes] == [(1, 2, 0), (2, 0, 0)]
    assert st.any_full and st.reset_count == 0
    assert st.inks == {"Schwarz": 105, "Gelb": 105}
    assert st.serial == "TEST000001"


def test_kissen_mit_einem_byte_ohne_zaehler():
    st = status.parse(block((0x37, b"\x01\x01\x02")))
    assert [(b.state, b.reset_count) for b in st.boxes] == [(1, None), (2, None)]
    assert st.reset_count is None
    assert st.boxes[0].state_text == "fast voll"


def test_seriennummer_roh_fuer_hash_bereinigt_fuer_anzeige():
    st = status.parse(block((0x40, b"AB\x00\r\n")))
    assert st.serial_raw == b"AB\x00\r\n"
    assert st.serial == "AB"


def test_ohne_fuehrendes_nullbyte_und_mit_versatz():
    raw = block((0x01, b"\x04"))
    assert status.parse(raw.lstrip(b"\x00")).state == 4
    assert status.parse(b"Muell" + raw).state == 4


def test_unbekannte_codes_als_text():
    st = status.parse(block((0x01, b"\x63"), (0x02, b"\x99"), (0x37, b"\x02\x07\x01")))
    assert st.state_text == "unbekannt (0x63)"
    assert st.error_text == "Fehler 0x99"
    assert st.boxes[0].state_text == "unbekannt (7)"


def test_leer_oder_kaputt_ist_ungueltig():
    for data in (None, b"", b"@BDC ST2\r\n", b"irgendwas", b"@BDC ST2\r\n\xff\xff\x01"):
        assert not status.parse(data).valid


def test_zufaellige_bloecke_werfen_nie():
    rnd = random.Random(42)
    good = block((0x01, b"\x00"), (0x37, b"\x02\x02\x00\x00\x00"), (0x40, b"TEST000001"))
    for _ in range(3000):
        data = bytearray(good)
        for _ in range(rnd.randint(1, 6)):
            op = rnd.random()
            pos = rnd.randrange(len(data))
            if op < 0.4:
                data[pos] = rnd.randrange(256)
            elif op < 0.7:
                del data[pos:pos + rnd.randint(1, 5)]
            else:
                data[pos:pos] = bytes(rnd.randrange(256) for _ in range(rnd.randint(1, 5)))
            if not data:
                break
        st = status.parse(bytes(data))
        st.to_dict()
