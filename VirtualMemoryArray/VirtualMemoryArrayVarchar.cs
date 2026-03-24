using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace VirtualMemorySimulator
{
    public class VirtualMemoryArrayVarchar : IVirtualMemoryArray<string>
    {
        private const int PAGE_SIZE_BYTES = 512;
        private const int PAGE_HEADER_SIZE = 512;
        private const int TOTAL_PAGE_SIZE = PAGE_HEADER_SIZE + PAGE_SIZE_BYTES;
        private const int POINTERS_PER_PAGE = PAGE_SIZE_BYTES / sizeof(int);
        private const int BUFFER_SIZE_PAGES = 3;
        private const string SIGNATURE = "VM";
        private const char TYPE_VARCHAR = 'V';

        private int _maxStringLength;

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct FileHeader
        {
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 2)]
            public byte[] Signature;
            public long ArraySize;
            public char ElementType;
            public int MaxStringLength;
        }

        private struct PageInMemory
        {
            public long AbsolutePageNumber;
            public bool IsDirty;
            public DateTime LastAccessTime;
            public byte[] Bitmap;
            public int[] Pointers;
        }

        private FileStream _pointerFileStream;
        private FileStream _dataFileStream;
        private readonly string _pointerFilePath;
        private readonly string _dataFilePath;
        private long _arraySize;
        private int _totalPagesInFile;
        private PageInMemory[] _pageBuffer;
        private readonly object _lockObject = new object();
        private bool _isOpen = false;
        private long _nextFreeDataPosition;

        public bool IsOpen { get { return _isOpen; } }
        public long ArraySize { get { return _arraySize; } }

        public VirtualMemoryArrayVarchar(string filePath, long arraySize, int maxStringLength)
        {
            _arraySize = arraySize;
            _maxStringLength = maxStringLength;

            _pointerFilePath = filePath;
            _dataFilePath = Path.ChangeExtension(filePath, ".dat");
            _totalPagesInFile = (int)Math.Ceiling((double)arraySize / POINTERS_PER_PAGE);

            try
            {
                InitializeFiles();

                _pageBuffer = new PageInMemory[BUFFER_SIZE_PAGES];
                for (int i = 0; i < BUFFER_SIZE_PAGES; i++)
                {
                    _pageBuffer[i].Bitmap = new byte[PAGE_HEADER_SIZE];
                    _pageBuffer[i].Pointers = new int[POINTERS_PER_PAGE];
                    _pageBuffer[i].AbsolutePageNumber = -1;
                    _pageBuffer[i].IsDirty = false;
                    _pageBuffer[i].LastAccessTime = DateTime.MinValue;
                }

                for (int i = 0; i < Math.Min(BUFFER_SIZE_PAGES, _totalPagesInFile); i++)
                {
                    LoadPageIntoBuffer(i, i);
                }

                _isOpen = true;
            }
            catch (Exception ex)
            {
                throw new IOException($"Ошибка при инициализации виртуальной памяти: {ex.Message}", ex);
            }
        }

        private void InitializeFiles()
        {
            bool pointerFileExists = File.Exists(_pointerFilePath);
            bool dataFileExists = File.Exists(_dataFilePath);

            _pointerFileStream = new FileStream(_pointerFilePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            _dataFileStream = new FileStream(_dataFilePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

            if (!pointerFileExists || _pointerFileStream.Length == 0)
            {
                InitializePointerFile();
            }
            else
            {
                LoadPointerHeaderAndValidate();
            }

            if (!dataFileExists || _dataFileStream.Length == 0)
            {
                _dataFileStream.SetLength(0);
                _nextFreeDataPosition = 0;
            }
            else
            {
                _dataFileStream.Seek(0, SeekOrigin.End);
                _nextFreeDataPosition = _dataFileStream.Length;
            }
        }

        private void InitializePointerFile()
        {
            byte[] signatureBytes = Encoding.ASCII.GetBytes(SIGNATURE);
            BinaryWriter writer = new BinaryWriter(_pointerFileStream);

            writer.Write(signatureBytes);
            writer.Write(_arraySize);
            writer.Write(TYPE_VARCHAR);
            writer.Write(_maxStringLength);

            long totalFileSize = 2 + 8 + 2 + 4 + (long)_totalPagesInFile * TOTAL_PAGE_SIZE;

            try
            {
                _pointerFileStream.SetLength(totalFileSize);

                for (long i = 0; i < _totalPagesInFile; i++)
                {
                    long offset = GetPageOffsetInFile(i);
                    _pointerFileStream.Seek(offset + PAGE_HEADER_SIZE, SeekOrigin.Begin);
                    BinaryWriter pageWriter = new BinaryWriter(_pointerFileStream);
                    for (int j = 0; j < POINTERS_PER_PAGE; j++)
                    {
                        pageWriter.Write(-1);
                    }
                }
            }
            catch (IOException ex)
            {
                throw new IOException($"Недостаточно места на диске для создания файла.", ex);
            }

            writer.Flush();
        }

        private void LoadPointerHeaderAndValidate()
        {
            _pointerFileStream.Seek(0, SeekOrigin.Begin);
            byte[] signatureBuffer = new byte[2];
            _pointerFileStream.Read(signatureBuffer, 0, 2);
            string signature = Encoding.ASCII.GetString(signatureBuffer);

            if (signature != SIGNATURE)
                throw new InvalidDataException($"Сигнатура файла не соответствует ожидаемой '{SIGNATURE}'.");

            BinaryReader reader = new BinaryReader(_pointerFileStream);
            long fileArraySize = reader.ReadInt64();
            char fileElementType = reader.ReadChar();
            int fileMaxStringLength = reader.ReadInt32();

            if (fileArraySize != _arraySize)
                throw new InvalidDataException($"Размерность массива в файле ({fileArraySize}) не соответствует указанной ({_arraySize}).");

            if (fileElementType != TYPE_VARCHAR)
                throw new InvalidDataException($"Тип элементов в файле ({fileElementType}) не соответствует ожидаемому ({TYPE_VARCHAR}).");

            if (fileMaxStringLength != _maxStringLength)
                throw new InvalidDataException($"Максимальная длина строки в файле ({fileMaxStringLength}) не соответствует указанной ({_maxStringLength}).");
        }

        private long GetPageOffsetInFile(long pageNumber)
        {
            if (pageNumber < 0 || pageNumber >= _totalPagesInFile)
                throw new ArgumentOutOfRangeException(nameof(pageNumber));

            const long headerSize = 2 + 8 + 2 + 4;
            return headerSize + pageNumber * TOTAL_PAGE_SIZE;
        }

        private void LoadPageIntoBuffer(int bufferSlot, long pageNumber)
        {
            try
            {
                long offset = GetPageOffsetInFile(pageNumber);
                _pointerFileStream.Seek(offset, SeekOrigin.Begin);

                int bytesRead = _pointerFileStream.Read(_pageBuffer[bufferSlot].Bitmap, 0, PAGE_HEADER_SIZE);
                if (bytesRead != PAGE_HEADER_SIZE)
                    throw new IOException($"Ошибка чтения битовой карты страницы {pageNumber}.");

                byte[] pointerBytes = new byte[PAGE_SIZE_BYTES];
                bytesRead = _pointerFileStream.Read(pointerBytes, 0, PAGE_SIZE_BYTES);
                if (bytesRead != PAGE_SIZE_BYTES)
                    throw new IOException($"Ошибка чтения указателей страницы {pageNumber}.");

                Buffer.BlockCopy(pointerBytes, 0, _pageBuffer[bufferSlot].Pointers, 0, PAGE_SIZE_BYTES);

                _pageBuffer[bufferSlot].AbsolutePageNumber = pageNumber;
                _pageBuffer[bufferSlot].IsDirty = false;
                _pageBuffer[bufferSlot].LastAccessTime = DateTime.Now;
            }
            catch (Exception ex)
            {
                throw new IOException($"Ошибка при загрузке страницы {pageNumber}: {ex.Message}", ex);
            }
        }

        private void FlushPageFromBuffer(int bufferSlot)
        {
            if (_pageBuffer[bufferSlot].AbsolutePageNumber == -1 || !_pageBuffer[bufferSlot].IsDirty)
                return;

            try
            {
                long pageNumber = _pageBuffer[bufferSlot].AbsolutePageNumber;
                long offset = GetPageOffsetInFile(pageNumber);
                _pointerFileStream.Seek(offset, SeekOrigin.Begin);

                _pointerFileStream.Write(_pageBuffer[bufferSlot].Bitmap, 0, PAGE_HEADER_SIZE);

                byte[] pointerBytes = new byte[PAGE_SIZE_BYTES];
                Buffer.BlockCopy(_pageBuffer[bufferSlot].Pointers, 0, pointerBytes, 0, PAGE_SIZE_BYTES);
                _pointerFileStream.Write(pointerBytes, 0, PAGE_SIZE_BYTES);

                _pageBuffer[bufferSlot].IsDirty = false;
                _pointerFileStream.Flush();
            }
            catch (Exception ex)
            {
                throw new IOException($"Ошибка при выгрузке страницы {_pageBuffer[bufferSlot].AbsolutePageNumber}: {ex.Message}", ex);
            }
        }

        private int GetBufferSlotForElement(long elementIndex)
        {
            if (elementIndex < 0 || elementIndex >= _arraySize)
                throw new IndexOutOfRangeException($"Индекс {elementIndex} вне границ массива (0..{_arraySize - 1}).");

            if (!_isOpen)
                throw new InvalidOperationException("Массив не открыт.");

            long requiredPageNumber = elementIndex / POINTERS_PER_PAGE;

            for (int i = 0; i < BUFFER_SIZE_PAGES; i++)
            {
                if (_pageBuffer[i].AbsolutePageNumber == requiredPageNumber)
                {
                    _pageBuffer[i].LastAccessTime = DateTime.Now;
                    return i;
                }
            }

            int slotToReplace = FindSlotForReplacement();

            FlushPageFromBuffer(slotToReplace);
            LoadPageIntoBuffer(slotToReplace, requiredPageNumber);

            return slotToReplace;
        }

        private int FindSlotForReplacement()
        {
            int oldestSlot = 0;
            DateTime oldestTime = DateTime.MaxValue;

            for (int i = 0; i < BUFFER_SIZE_PAGES; i++)
            {
                if (_pageBuffer[i].AbsolutePageNumber == -1)
                    return i;

                if (_pageBuffer[i].LastAccessTime < oldestTime)
                {
                    oldestTime = _pageBuffer[i].LastAccessTime;
                    oldestSlot = i;
                }
            }
            return oldestSlot;
        }

        private int WriteStringToDataFile(string value)
        {
            byte[] stringBytes = Encoding.Unicode.GetBytes(value);
            byte[] lengthBytes = BitConverter.GetBytes(stringBytes.Length);

            long position = _nextFreeDataPosition;

            _dataFileStream.Seek(position, SeekOrigin.Begin);
            _dataFileStream.Write(lengthBytes, 0, 4);
            _dataFileStream.Write(stringBytes, 0, stringBytes.Length);
            _dataFileStream.Flush();

            _nextFreeDataPosition = _dataFileStream.Length;

            return (int)position;
        }

        private string ReadStringFromDataFile(int position)
        {
            if (position == -1) return null;

            _dataFileStream.Seek(position, SeekOrigin.Begin);

            byte[] lengthBytes = new byte[4];
            _dataFileStream.Read(lengthBytes, 0, 4);
            int stringLength = BitConverter.ToInt32(lengthBytes, 0);

            byte[] stringBytes = new byte[stringLength];
            _dataFileStream.Read(stringBytes, 0, stringLength);

            return Encoding.Unicode.GetString(stringBytes);
        }

        public string this[long index]
        {
            get
            {
                lock (_lockObject)
                {
                    int bufferSlot = GetBufferSlotForElement(index);
                    int pointerIndex = (int)(index % POINTERS_PER_PAGE);
                    int position = _pageBuffer[bufferSlot].Pointers[pointerIndex];

                    if (position == -1) return null;

                    return ReadStringFromDataFile(position);
                }
            }
            set
            {
                lock (_lockObject)
                {
                    if (value != null && Encoding.Unicode.GetByteCount(value) > _maxStringLength * 2)
                        throw new ArgumentException($"Строка слишком длинная. Максимальная длина: {_maxStringLength} символов.");

                    int bufferSlot = GetBufferSlotForElement(index);
                    int pointerIndex = (int)(index % POINTERS_PER_PAGE);
                    int currentPosition = _pageBuffer[bufferSlot].Pointers[pointerIndex];

                    if (value == null)
                    {
                        if (currentPosition != -1)
                        {
                            _pageBuffer[bufferSlot].Pointers[pointerIndex] = -1;
                            _pageBuffer[bufferSlot].IsDirty = true;

                            int byteIndex = pointerIndex / 8;
                            int bitIndex = pointerIndex % 8;
                            _pageBuffer[bufferSlot].Bitmap[byteIndex] |= (byte)(1 << bitIndex);

                            _pageBuffer[bufferSlot].LastAccessTime = DateTime.Now;
                        }
                    }
                    else
                    {
                        int newPosition = WriteStringToDataFile(value);

                        if (currentPosition != newPosition)
                        {
                            _pageBuffer[bufferSlot].Pointers[pointerIndex] = newPosition;
                            _pageBuffer[bufferSlot].IsDirty = true;

                            int byteIndex = pointerIndex / 8;
                            int bitIndex = pointerIndex % 8;
                            _pageBuffer[bufferSlot].Bitmap[byteIndex] |= (byte)(1 << bitIndex);

                            _pageBuffer[bufferSlot].LastAccessTime = DateTime.Now;
                        }
                    }
                }
            }
        }

        public void Flush()
        {
            if (!_isOpen) return;

            lock (_lockObject)
            {
                try
                {
                    for (int i = 0; i < BUFFER_SIZE_PAGES; i++)
                    {
                        FlushPageFromBuffer(i);
                    }
                    _pointerFileStream?.Flush();
                    _dataFileStream?.Flush();
                }
                catch (Exception ex)
                {
                    throw new IOException($"Ошибка при синхронизации буфера: {ex.Message}", ex);
                }
            }
        }

        public void Close()
        {
            if (_isOpen)
            {
                Flush();
                _pointerFileStream?.Close();
                _dataFileStream?.Close();
                _isOpen = false;
            }
        }

        public void Dispose()
        {
            Close();
            _pointerFileStream?.Dispose();
            _dataFileStream?.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}