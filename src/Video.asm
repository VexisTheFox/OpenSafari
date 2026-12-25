; The code that Engine.cs puts into WebKit2.dll, for people to read; the build does not use it. Intel syntax, addresses of webkit-2413.
; Besides these blocks: the colour type of the picture is BGRA (6) and opaque (1), and there is no copy of it to free.

; Direct3DPresenter::paintCurrentFrame: the locked picture as it is, only the part under the tile (context.clipBounds(), two pixels around it)
at 0x102c968
mov rax,[rsp+0x40]
mov [rsp+0x28],rax
mov [rsp+0x48],rbx
mov rcx,[rsp+0x50]
mov rax,[rcx]
lea rdx,[rsp+0x70]
call qword ptr [rax+0x1f0]  ; context.clipBounds()
movups xmm1,[rsp+0x70]
cvtdq2ps xmm1,xmm1
mov rax,[rsp+0x58]
movups xmm0,[rax]
movq xmm3,qword ptr [rsp+0xf8]
cvtdq2ps xmm3,xmm3
pshufd xmm4,xmm0,0xee
movaps xmm2,xmm3
divps xmm2,xmm4
pshufd xmm5,xmm1,0xee
subps xmm1,xmm0
addps xmm5,xmm1
mulps xmm1,xmm2
mulps xmm5,xmm2
mov eax,0x40000000
movd xmm4,eax
pshufd xmm4,xmm4,0
subps xmm1,xmm4
addps xmm5,xmm4
xorps xmm4,xmm4
maxps xmm1,xmm4
minps xmm5,xmm3
cvttps2dq xmm1,xmm1
cvttps2dq xmm5,xmm5
movq rax,xmm1
psubd xmm5,xmm1
movq rdx,xmm5
test edx,edx
jle skip
mov r14,rdx
sar r14,32
jle skip
mov [rsp+0x34],edx
mov rcx,rax
shr rcx,32
imul ecx,r12d
mov eax,eax
lea rax,[rcx+rax*4]
add [rsp+0x28],rax
cvtdq2ps xmm1,xmm1
cvtdq2ps xmm5,xmm5
movlhps xmm1,xmm5
movlhps xmm2,xmm2
divps xmm1,xmm2
movq xmm0,xmm0
addps xmm1,xmm0
lea rax,[rsp+0xe0]
movups [rax],xmm1
mov [rsp+0x58],rax
jmp 0x102caf0
skip:
mov rcx,[rdi+0x58]
mov rax,[rcx]
call qword ptr [rax+0x70]
jmp 0x102cc83

; "size" (in the space left over there): SetVideoPosition when the film is shown at another size, in pixels of the screen
size:
push rbx
sub rsp,0x40
mov rbx,rcx
lea rcx,[rbx+0x48]
lea rdx,[rsp+0x38]
call weak
mov rcx,[rsp+0x38]
jrcxz out
movq xmm0,qword ptr [rcx+0xd0]
movq qword ptr [rsp+0x30],xmm0
call release
xor ecx,ecx
call scale
shufps xmm0,xmm0,0
cvtdq2ps xmm1,[rsp+0x30]
mulps xmm1,xmm0
cvtps2dq xmm1,xmm1
movq rax,xmm1
test eax,eax
jle out
mov rdx,[rbx+0xf8]
mov rcx,[rdx+0x78]
cmp [rcx+0x18],rax
je out
cmp dword ptr [rdx+0x50],2 ; stopped: a new size would end the film with an error
je out
mov [rsp+0x28],rax
and qword ptr [rsp+0x20],0
mov rcx,[rbx+0xf0]
jrcxz out
mov rax,[rcx]
xor edx,edx
lea r8,[rsp+0x20]
call qword ptr [rax+0x28]
out:
mov rax,[rbx+0xf8]
mov rcx,[rax+0x78]
add rsp,0x40
pop rbx
ret

; MediaPlayerPrivateMediaFoundation::setNaturalSize: only the first time for each film
at 0x1029630
cmp qword ptr [rcx+0xc4],0
jne done
mov rax,[rdx]
mov [rcx+0xc4],rax
done:
ret

; MediaPlayerPrivateMediaFoundation::paint: "size" first
at 0x1028bd3
mov rax,[rbx+0xf8]
test rax,rax
je 0x1028bfa
mov rcx,rbx
call size
jrcxz 0x1028bfa
push rdi
pop rdx
push rsi
pop r8
add rsp,0x20
pop rbx
pop rdi
pop rsi
jmp paintCurrentFrame

; MediaPlayerPrivateMediaFoundation::setVolume and setMuted: "muted" is the sign of the volume it keeps
at 0x1028a70
movd eax,xmm1
mov edx,[rcx+0x9c]
and edx,0x80000000
or eax,edx
mov [rcx+0x9c],eax
give:
movd xmm1,eax
xorps xmm0,xmm0
maxss xmm1,xmm0
jmp setAllChannelVolumes
at 0x1028aa0
movzx edx,dl
shl edx,31
mov eax,[rcx+0x9c]
btr eax,31
or eax,edx
mov [rcx+0x9c],eax
jmp give
